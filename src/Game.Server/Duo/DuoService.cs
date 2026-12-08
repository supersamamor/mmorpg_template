using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Game.Server.Accounts;
using Game.Server.Chat;
using Game.Server.Net;
using Game.Server.Party;
using Game.Server.World;
using Game.Server.World.Duo;
using Game.Shared.Definitions;
using Game.Shared.Duo;
using Game.Shared.Protocol;
using Game.Shared.Time;
using Game.Shared.Vocabulary;

namespace Game.Server.Duo;

/// <summary>
/// The duo bond (T-1019, ARCHITECTURE §6.16): profile cards, the discover list, asking and answering, the bond with its affinity, and breaking it. The server decides
/// every change; the store (<see cref="IDuoStore"/>: the database, or memory on a server without one) holds cards and bonds, this service holds a copy for the
/// characters that play here and tells them.
/// <list type="bullet">
/// <item><b>The card</b> (<c>duo_card</c>): option ids only, checked against <c>balance.yaml</c> <c>duo</c> (<see cref="DuoRules.CheckCard"/>): anything else is
/// <c>invalid_card</c>. No free text, so nothing to moderate.</item>
/// <item><b>The discover list</b> (<c>duo_discover</c>): the characters that play on this process (one process per world), are looking for a duo, have no bond, and are
/// not blocked by the asker nor block it; by name, in pages of <c>duo.discover_page_size</c>; a rate bucket of its own.</item>
/// <item><b>Asking</b> (<c>duo_ask</c> by name or by a list entry's id, <c>duo_answer</c>): like a party invite: per-account rate limit, a block either way reads as
/// <c>not_online</c>, one waiting ask per asked character and per asker, <c>duo.ask_timeout_ms</c>, held in memory. One bond per character; the store checks it
/// again in the transaction that makes the bond, together with the re-bond wait.</item>
/// <item><b>Affinity</b>: the tick's duo systems put what a bond earned in the <see cref="DuoRoster"/> (kills near each other, the check-in); every pulse the service
/// has the store count it (<see cref="DuoRules"/>: the daily cap, the game day, the live events' bonus) and tells both.</item>
/// <item><b>Breaking</b> (<c>duo_break</c>): at once, by either side, nothing asked of the other; both wait <c>duo.rebond_cooldown_ms</c> before a new bond. Nothing
/// was ever shared, so there is nothing to split.</item>
/// <item><b>The check-in, the teleport, the revive</b>: checked here for what needs no map (a bond, a partner who plays), then queued for the tick, which decides.</item>
/// </list>
/// Messages are handled off the tick; every change runs one at a time through one gate (bonds are rare, and each change is a store call). Thread-safe.
/// </summary>
public sealed class DuoService : IAsyncDisposable
{
    private const int SweepEveryPulses = 120;

    private readonly DuoContent _content;
    private readonly DuoBalanceDef _rules;
    private readonly DuoOptions _options;
    private readonly IDuoStore _store;
    private readonly DuoRoster _roster;
    private readonly IPartyDirectory _directory;
    private readonly Func<IIntent, bool> _enqueue;
    private readonly IClock _clock;
    private readonly Func<long> _gameDay;
    private readonly TimeProvider _time;
    private readonly IServerLog _log;
    private readonly ChatLimits _limits;
    private readonly ChatLimits _looks;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<Guid, Member> _members = new();          // characters welcomed here, while the server holds them
    private readonly Dictionary<EntityId, Guid> _keys = new();
    private readonly Dictionary<long, Bond> _bonds = new();              // the bonds of those, as last read or changed
    private readonly Dictionary<Guid, Ask> _asks = new();                // by the asked character
    private readonly HashSet<Guid> _dirty = new();                       // members whose duo message may have changed
    private readonly CancellationTokenSource _stop = new();
    private readonly DuoProfileMessage _options0;
    private long _pulses;
    private Task? _loop;
    private int _disposed;

    /// <summary>
    /// Creates the service over the shared <paramref name="roster"/>. <paramref name="enqueue"/> queues a tick intent (the gateway's); <paramref name="clock"/> is the
    /// tick systems' monotonic clock (cooldowns); <paramref name="gameDay"/> is the calendar's game day now (0 while unknown).
    /// </summary>
    public DuoService(DuoContent content, DuoOptions options, IDuoStore store, DuoRoster roster, IPartyDirectory directory, Func<IIntent, bool> enqueue, IClock clock,
        Func<long> gameDay, TimeProvider time, IServerLog log)
    {
        _content = content;
        _rules = content.Balance;
        _options = options;
        _store = store;
        _roster = roster;
        _directory = directory;
        _enqueue = enqueue;
        _clock = clock;
        _gameDay = gameDay;
        _time = time;
        _log = log;
        _limits = new ChatLimits(new ChatOptions { LinesPerMinute = options.IntentsPerMinute, Burst = options.IntentBurst }, time);
        _looks = new ChatLimits(new ChatOptions { LinesPerMinute = options.LooksPerMinute, Burst = options.LookBurst }, time);
        _options0 = new DuoProfileMessage(Options(_rules.Playstyles), Options(_rules.Shifts), Options(_rules.Voices), Options(_rules.Tags), _rules.MaxTags, DuoRules.EmptyCard);
    }

    /// <summary>Starts the pulse.</summary>
    public void Start() => _loop ??= Task.Run(() => LoopAsync(_stop.Token));

    /// <summary>Bonds held here now (tests, status).</summary>
    public int BondCount => _bonds.Count;

    // ---- what the gateway calls --------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Handles one duo message of <paramref name="peer"/> (a character that plays now). Never throws for what a client sent; a database that does not answer refuses
    /// it as <c>unavailable</c>.
    /// </summary>
    public async Task HandleAsync(ChatPeer peer, ClientMessage message, CancellationToken cancellation)
    {
        var outbox = new Outbox();
        var held = false;
        try
        {
            if (KeyOf(peer) is not { } me)
            {
                outbox.Refuse(peer.Character, message.Type, DuoReasons.Unavailable);   // a dev login on a server with a database: it has no stored character
                return;
            }
            var limits = message is DuoDiscoverMessage ? _looks : _limits;
            if (!limits.TryTake(peer.AccountId is { } account ? ChatLimits.Of(account) : ChatLimits.Of(peer.Character), out var wait))
            {
                outbox.Refuse(peer.Character, message.Type, DuoReasons.RateLimited, wait);
                return;
            }
            await _gate.WaitAsync(cancellation).ConfigureAwait(false);
            held = true;
            if (!_members.TryGetValue(me, out var member) || member.Entity != peer.Character) member = await EnterAsync(peer, me, outbox, cancellation).ConfigureAwait(false);
            switch (message)
            {
                case DuoCardMessage card: await SaveCardAsync(member, card.Card, outbox, cancellation).ConfigureAwait(false); break;
                case DuoDiscoverMessage discover: Discover(peer, member, discover.Page, outbox); break;
                case DuoAskMessage ask: AskFor(peer, member, ask, outbox); break;
                case DuoAnswerMessage answer: await AnswerAsync(peer, member, answer.Accept, outbox, cancellation).ConfigureAwait(false); break;
                case DuoBreakMessage: await BreakAsync(member, outbox, cancellation).ConfigureAwait(false); break;
                case DuoCheckInMessage: Queue(member, message.Type, new DuoCheckIn(member.Entity), outbox); break;
                case DuoTeleportMessage: Queue(member, message.Type, new DuoTeleport(member.Entity), outbox); break;
                case DuoReviveMessage: Queue(member, message.Type, new DuoRevive(member.Entity), outbox); break;
            }
            Flush(outbox);
        }
        catch (StoreUnavailableException e)
        {
            _log.Warn($"[duo] {message.Type} of {peer.Character}: {e.Message}.");
            outbox.Refuse(peer.Character, message.Type, DuoReasons.Unavailable);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            _log.Error($"[duo] {message.Type} of {peer.Character} failed.", e);
        }
        finally
        {
            if (held) _gate.Release();
            Send(outbox);
        }
    }

    /// <summary>
    /// A session (re)took <paramref name="character"/> and had its welcome (a sign-in, a resume, a takeover): what a card may say, its own card, its bond and any
    /// waiting ask go to it, and its partner sees it online. Any thread: the store is read in the background.
    /// </summary>
    public void Welcomed(EntityId character) => _ = Task.Run(() => WelcomeAsync(character, _stop.Token));

    /// <summary><see cref="Welcomed"/>, awaited (tests).</summary>
    public async Task WelcomeAsync(EntityId character, CancellationToken cancellation)
    {
        var outbox = new Outbox();
        var held = false;
        try
        {
            ChatPeer? peer = null;
            for (var i = 0; i < 50 && (peer = _directory.Playing(character)) is null; i++)
                await Task.Delay(TimeSpan.FromMilliseconds(100), _time, cancellation).ConfigureAwait(false);
            if (peer is null || KeyOf(peer) is not { } me) return;
            await _gate.WaitAsync(cancellation).ConfigureAwait(false);
            held = true;
            var member = await EnterAsync(peer, me, outbox, cancellation).ConfigureAwait(false);
            member.Sent = null;   // a resume gets its bond again even when nothing changed
            _dirty.Add(me);
            outbox.Add(character, _options0 with { Card = member.Card });
            if (_asks.TryGetValue(me, out var ask) && ask.ExpiresAt > Now) outbox.Add(character, AskedOf(ask));
            Flush(outbox);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (StoreUnavailableException e)
        {
            _log.Warn($"[duo] the bond of {character} could not be read: {e.Message}.");
        }
        catch (Exception e)
        {
            _log.Error($"[duo] welcoming {character} failed.", e);
        }
        finally
        {
            if (held) _gate.Release();
            Send(outbox);
        }
    }

    // ---- entering and leaving ----------------------------------------------------------------------------------------------------------------

    /// <summary>The member for <paramref name="peer"/>, read from the store when it is new here (or came back as a new entity). Under the gate.</summary>
    private async Task<Member> EnterAsync(ChatPeer peer, Guid me, Outbox outbox, CancellationToken cancellation)
    {
        if (_members.TryGetValue(me, out var known))
        {
            if (known.Entity == peer.Character) return known;
            Leave(known);   // the same character under a new entity: its earlier stay ended without a pulse in between
        }
        var stored = await _store.LoadAsync(me, peer.Name, cancellation).ConfigureAwait(false);
        var member = new Member(me, peer.Character, peer.Name) { Card = DuoRules.Clean(_rules, stored.Card), UnbondedAt = stored.UnbondedAt };
        _members[me] = member;
        _keys[peer.Character] = me;
        if (stored.Bond is { } record)
        {
            if (!_bonds.TryGetValue(record.Id, out var bond)) _bonds[record.Id] = bond = BondOf(record);   // a bond both hold here is the fresher copy
            member.Bond = bond.Id;
            Views(bond);
            _dirty.Add(bond.Other(me));
        }
        _dirty.Add(me);
        return member;
    }

    /// <summary>The server let <paramref name="member"/> go: it is forgotten here; its partner sees it gone. Under the gate.</summary>
    private void Leave(Member member)
    {
        _members.Remove(member.Key);
        _keys.Remove(member.Entity);
        _dirty.Remove(member.Key);
        _roster.Remove(member.Entity);
        _asks.Remove(member.Key);
        foreach (var (to, ask) in _asks.ToList())
            if (ask.From == member.Key) _asks.Remove(to);
        if (member.Bond == 0 || !_bonds.TryGetValue(member.Bond, out var bond)) return;
        if (_members.ContainsKey(bond.Other(member.Key)))
        {
            Views(bond);
            _dirty.Add(bond.Other(member.Key));
        }
        else _bonds.Remove(bond.Id);
    }

    // ---- intents -----------------------------------------------------------------------------------------------------------------------------

    private async Task SaveCardAsync(Member member, DuoCardRecord card, Outbox outbox, CancellationToken cancellation)
    {
        if (DuoRules.CheckCard(_rules, card) is { } reason)
        {
            outbox.Refuse(member.Entity, MessageTypes.DuoCard, reason);
            return;
        }
        var clean = DuoRules.Clean(_rules, card);
        if (!await _store.SaveCardAsync(member.Key, clean, Now, cancellation).ConfigureAwait(false))
        {
            outbox.Refuse(member.Entity, MessageTypes.DuoCard, DuoReasons.Unavailable);
            return;
        }
        member.Card = clean;
        outbox.Add(member.Entity, _options0 with { Card = clean });
        outbox.Add(member.Entity, new DuoNoticeMessage(DuoNotices.CardSaved));
    }

    private void Discover(ChatPeer peer, Member me, int page, Outbox outbox)
    {
        var found = new List<(ChatPeer Peer, Member Member)>();
        foreach (var other in _members.Values)
        {
            if (other.Key == me.Key || !other.Card.Looking || other.Bond != 0) continue;
            if (_directory.Playing(other.Entity) is not { } playing) continue;
            if (_directory.Blocks(playing, peer) || _directory.Blocks(peer, playing)) continue;   // either way: neither sees the other
            found.Add((playing, other));
        }
        found.Sort((a, b) =>
        {
            var byName = string.Compare(a.Member.Name, b.Member.Name, StringComparison.OrdinalIgnoreCase);
            return byName != 0 ? byName : a.Member.Entity.Value.CompareTo(b.Member.Entity.Value);
        });
        var size = Math.Clamp(_rules.DiscoverPageSize, 1, DuoRules.MaxPageSize);
        var last = Math.Max(0, (found.Count - 1) / size);
        page = Math.Clamp(page, 0, last);
        var entries = found.Skip(page * size).Take(size).Select(f => new DuoListEntryRecord(f.Member.Entity.Value, f.Member.Name, f.Member.Card)).ToArray();
        outbox.Add(me.Entity, new DuoListMessage(page, page < last, entries));
    }

    private void AskFor(ChatPeer asker, Member me, DuoAskMessage message, Outbox outbox)
    {
        const string intent = MessageTypes.DuoAsk;
        var now = Now;
        // What is about the asker alone comes first: it says nothing of anybody else, and "you must wait" is more use than "not online".
        if (me.Bond != 0)
        {
            outbox.Refuse(me.Entity, intent, DuoReasons.AlreadyBonded, name: message.Name);
            return;
        }
        if (WaitMs(me, now) is > 0 and var mine)
        {
            outbox.Refuse(me.Entity, intent, DuoReasons.Cooldown, Seconds(mine), message.Name);
            return;
        }
        var target = message.Target is { } id ? _directory.Playing(new EntityId(id)) : ChatNames.Key(message.Name) is { } key ? _directory.Online(key) : null;
        if (target is not null && target.Character == asker.Character)
        {
            outbox.Refuse(me.Entity, intent, DuoReasons.InvalidTarget, name: message.Name);
            return;
        }
        // A block either way reads as "not online": neither learns anything it would not learn from a player who left. So does a character the store cannot keep.
        if (target is null || _directory.Blocks(target, asker) || _directory.Blocks(asker, target) || KeyOf(target) is not { } them)
        {
            outbox.Refuse(me.Entity, intent, DuoReasons.NotOnline, name: message.Name);
            return;
        }
        var name = target.Name;
        _members.TryGetValue(them, out var other);
        if (other is { Bond: not 0 })
        {
            outbox.Refuse(me.Entity, intent, DuoReasons.AlreadyBonded, name: name);
            return;
        }
        if (other is not null && WaitMs(other, now) > 0)
        {
            outbox.Refuse(me.Entity, intent, DuoReasons.Cooldown, name: name);
            return;
        }
        if ((_asks.TryGetValue(them, out var pending) && pending.ExpiresAt > now) || _asks.Values.Any(a => a.From == me.Key && a.ExpiresAt > now))
        {
            outbox.Refuse(me.Entity, intent, DuoReasons.AskPending, name: name);
            return;
        }
        var ask = new Ask(me.Key, me.Entity, me.Name, them, target.Character, name, now.AddMilliseconds(_rules.AskTimeoutMs));
        _asks[them] = ask;
        outbox.Add(target.Character, AskedOf(ask));
        outbox.Add(me.Entity, new DuoNoticeMessage(DuoNotices.AskSent, name));
    }

    private async Task AnswerAsync(ChatPeer peer, Member me, bool accept, Outbox outbox, CancellationToken cancellation)
    {
        const string intent = MessageTypes.DuoAnswer;
        if (!_asks.Remove(me.Key, out var ask) || ask.ExpiresAt <= Now || !_directory.Holds(ask.FromEntity) || !_members.TryGetValue(ask.From, out var asker)
            || asker.Entity != ask.FromEntity)
        {
            outbox.Refuse(me.Entity, intent, DuoReasons.NoAsk);
            return;
        }
        if (!accept)
        {
            outbox.Add(ask.FromEntity, new DuoNoticeMessage(DuoNotices.Declined, me.Name));
            return;
        }
        if (_directory.Playing(ask.FromEntity) is { } from && (_directory.Blocks(peer, from) || _directory.Blocks(from, peer)))   // a block made since the ask
        {
            outbox.Refuse(me.Entity, intent, DuoReasons.NoAsk);
            return;
        }
        var (refusal, record) = await _store.BondAsync(ask.From, me.Key, Now, _rules.RebondCooldownMs, cancellation).ConfigureAwait(false);
        if (refusal is not null || record is null)
        {
            outbox.Refuse(me.Entity, intent, refusal ?? DuoReasons.Unavailable, name: ask.FromName);
            return;
        }
        var bond = BondOf(record);
        _bonds[bond.Id] = bond;
        me.Bond = asker.Bond = bond.Id;
        Views(bond);
        _dirty.Add(me.Key);
        _dirty.Add(asker.Key);
        outbox.Add(me.Entity, new DuoNoticeMessage(DuoNotices.Bonded, asker.Name));
        outbox.Add(asker.Entity, new DuoNoticeMessage(DuoNotices.Bonded, me.Name));
        _log.Info($"[duo] bond {bond.Id} made.");
    }

    private async Task BreakAsync(Member me, Outbox outbox, CancellationToken cancellation)
    {
        if (me.Bond == 0)
        {
            outbox.Refuse(me.Entity, MessageTypes.DuoBreak, DuoReasons.NotBonded);
            return;
        }
        var now = Now;
        var record = await _store.BreakAsync(me.Key, now, cancellation).ConfigureAwait(false);
        var id = record?.Id ?? me.Bond;   // gone in the store already (its partner's account was erased): gone here too
        Broken(id, record is null ? null : now, outbox);
        _log.Info($"[duo] bond {id} broken.");
    }

    /// <summary>
    /// The bond <paramref name="id"/> is no more: both sides are free and are told, each with the other's name. <paramref name="at"/> is when it was broken, from
    /// which both wait before a new bond; null when it was not broken but went with a deleted or erased character (the one who stays does not wait). Under the gate.
    /// </summary>
    private void Broken(long id, DateTime? at, Outbox outbox)
    {
        _bonds.Remove(id, out var bond);
        foreach (var member in _members.Values)
        {
            if (member.Bond != id) continue;
            member.Bond = 0;
            if (at is not null) member.UnbondedAt = at;
            _roster.Remove(member.Entity);
            _dirty.Add(member.Key);
            outbox.Add(member.Entity, new DuoNoticeMessage(DuoNotices.Broken, bond?.NameOf(bond.Other(member.Key))));
        }
    }

    /// <summary>A check-in, a teleport or a revive: needs a bond and a partner who plays now; the rest (where the two are, the level, the cooldown) is the tick's.</summary>
    private void Queue(Member me, string intent, IIntent queued, Outbox outbox)
    {
        if (me.Bond == 0 || !_bonds.TryGetValue(me.Bond, out var bond))
        {
            outbox.Refuse(me.Entity, intent, DuoReasons.NotBonded);
            return;
        }
        if (!_members.TryGetValue(bond.Other(me.Key), out var partner) || _directory.Playing(partner.Entity) is null)
        {
            outbox.Refuse(me.Entity, intent, DuoReasons.PartnerAway);
            return;
        }
        if (!_enqueue(queued)) outbox.Refuse(me.Entity, intent, DuoReasons.Unavailable);
    }

    // ---- the pulse ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// One pulse (every <see cref="DuoOptions.PulseMs"/>): asks that expired are told and dropped, as are those whose asker or asked left; characters the server let
    /// go are forgotten; what the bonds earned on the tick is counted by the store; and each member whose bond, partner or cooldowns changed gets its <c>duo</c>.
    /// </summary>
    public async Task PulseAsync(CancellationToken cancellation)
    {
        var outbox = new Outbox();
        await _gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            var now = Now;
            foreach (var (to, ask) in _asks.ToList())
            {
                if (!_directory.Holds(ask.ToEntity) || !_directory.Holds(ask.FromEntity))
                {
                    _asks.Remove(to);
                    continue;
                }
                if (ask.ExpiresAt > now) continue;
                _asks.Remove(to);
                outbox.Add(ask.ToEntity, new DuoNoticeMessage(DuoNotices.Expired, ask.FromName));
                outbox.Add(ask.FromEntity, new DuoNoticeMessage(DuoNotices.Expired, ask.ToName));
            }
            foreach (var member in _members.Values.ToList())
                if (!_directory.Holds(member.Entity)) Leave(member);
            await CountAsync(outbox, cancellation).ConfigureAwait(false);
            while (_roster.TryTakeTouched(out var touched))
                if (_keys.TryGetValue(touched, out var key)) _dirty.Add(key);
            foreach (var member in _members.Values)
                if (member.Bond != 0 || member.Sent is null || WaitMs(member, now) > 0) _dirty.Add(member.Key);   // a partner's state and the game day are looked at each pulse
            Flush(outbox);
            if (++_pulses % SweepEveryPulses == 0) _roster.Sweep(_clock.NowMilliseconds);
        }
        finally
        {
            _gate.Release();
            Send(outbox);
        }
    }

    /// <summary>What the tick's duo systems put in the roster since the last pulse, bond by bond, in the order it was earned. Under the gate.</summary>
    private async Task CountAsync(Outbox outbox, CancellationToken cancellation)
    {
        Dictionary<long, List<(DuoEarning Earning, EntityId By)>>? earned = null;
        while (_roster.TryTakeEarned(out var e))
        {
            earned ??= new Dictionary<long, List<(DuoEarning, EntityId)>>();
            if (!earned.TryGetValue(e.Bond, out var list)) earned[e.Bond] = list = new List<(DuoEarning, EntityId)>();
            list.Add((new DuoEarning(e.GameDay, e.Points, e.BonusPercent, e.CheckIn), e.By));
        }
        if (earned is null) return;
        foreach (var (id, list) in earned)
        {
            if (!_bonds.TryGetValue(id, out var bond)) continue;   // broken since
            DuoEarnResult? result;
            try
            {
                result = await _store.EarnAsync(id, list.Select(l => l.Earning).ToArray(), _rules, cancellation).ConfigureAwait(false);
            }
            catch (StoreUnavailableException e)
            {
                _log.Warn($"[duo] affinity of bond {id} was not stored ({e.Message}): it is counted again at the next pulse.");
                foreach (var (earning, by) in list) _roster.Earn(new DuoEarned(id, earning.GameDay, earning.Points, earning.BonusPercent, earning.CheckIn, by));
                continue;
            }
            if (result is null)
            {
                Broken(id, null, outbox);   // gone in the store: its other side was deleted or erased
                continue;
            }
            var before = bond.Level;
            bond.Take(result.Bond, DuoRules.LevelOf(_rules, result.Bond.Affinity));
            _dirty.Add(bond.A);
            _dirty.Add(bond.B);
            var sides = new[] { bond.A, bond.B }.Select(k => _members.GetValueOrDefault(k)).Where(m => m is not null).Select(m => m!).ToArray();
            if (bond.Level != before)
            {
                Views(bond);
                if (bond.Level > before)
                    foreach (var side in sides) outbox.Add(side.Entity, new DuoNoticeMessage(DuoNotices.LevelUp, LevelName(bond.Level)));
            }
            foreach (var (earning, by) in list)
            {
                if (!earning.CheckIn) continue;
                foreach (var side in sides)
                    if (result.CheckedIn || side.Entity == by) outbox.Add(side.Entity, new DuoNoticeMessage(DuoNotices.CheckedIn, bond.NameOf(bond.Other(side.Key))));
                break;   // one notice a pulse, however often it was pressed
            }
        }
    }

    private async Task LoopAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(_options.PulseMs), _time, stop).ConfigureAwait(false);
                await PulseAsync(stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                _log.Error("[duo] the pulse failed.", e);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null) await _loop.ConfigureAwait(false);
        _stop.Dispose();
    }

    // ---- what a member is told ---------------------------------------------------------------------------------------------------------------

    /// <summary>Each dirty member gets its <c>duo</c> when it differs from what it was last sent. Under the gate.</summary>
    private void Flush(Outbox outbox)
    {
        if (_dirty.Count == 0) return;
        var now = Now;
        var clock = _clock.NowMilliseconds;
        var day = _gameDay();
        foreach (var key in _dirty)
        {
            if (!_members.TryGetValue(key, out var member)) continue;
            var (message, mark) = MessageOf(member, now, clock, day);
            if (string.Equals(member.Sent, mark, StringComparison.Ordinal)) continue;
            if (_directory.Playing(member.Entity) is null) continue;   // away: it gets it when it is back (its welcome clears Sent)
            member.Sent = mark;
            outbox.Add(member.Entity, message);
        }
        _dirty.Clear();
    }

    /// <summary>
    /// The <c>duo</c> message of <paramref name="member"/> and a mark of everything in it that does not merely count down, so it is sent again only when something
    /// changed: display data only (no cell of the partner, no number the client could act on).
    /// </summary>
    private (DuoMessage Message, string Mark) MessageOf(Member member, DateTime now, long clock, long day)
    {
        _bonds.TryGetValue(member.Bond, out var bond);
        var level = bond?.Level ?? 0;
        var teleportAt = _roster.ReadyAt(member.Key, DuoUnlocks.Teleport);
        var reviveAt = _roster.ReadyAt(member.Key, DuoUnlocks.Revive);
        var unlocks = new List<DuoUnlockRecord>(3);
        if (_rules.ExpStatus is { } exp) unlocks.Add(new DuoUnlockRecord(DuoUnlocks.ExpStatus, _content.ExpStatusName, exp.Level, level >= exp.Level, 0));
        if (_rules.Teleport is { } teleport) unlocks.Add(new DuoUnlockRecord(DuoUnlocks.Teleport, teleport.Name, teleport.Level, level >= teleport.Level, Math.Max(0, teleportAt - clock)));
        if (_rules.Revive is { } revive) unlocks.Add(new DuoUnlockRecord(DuoUnlocks.Revive, _content.ReviveName, revive.Level, level >= revive.Level, Math.Max(0, reviveAt - clock)));
        var cap = _rules.Affinity.DailyCap;
        if (bond is null)
        {
            var wait = WaitMs(member, now);
            return (new DuoMessage(null, 0, 0, null, 0, null, 0, cap, false, unlocks, wait),
                string.Create(CultureInfo.InvariantCulture, $"none|{(wait > 0 ? member.UnbondedAt!.Value.Ticks : 0)}|{Ended(teleportAt, clock)}|{Ended(reviveAt, clock)}"));
        }
        var otherKey = bond.Other(member.Key);
        DuoPartnerRecord partner;
        if (_members.TryGetValue(otherKey, out var other) && _directory.Playing(other.Entity) is { } playing)
        {
            var status = _roster.StatusOf(other.Entity);
            partner = new DuoPartnerRecord(other.Name, other.Entity.Value, true, status?.MapId ?? playing.MapId, status?.Dead ?? false);
        }
        else partner = new DuoPartnerRecord(bond.NameOf(otherKey), null, false, null, false);
        var affinity = bond.Affinity;
        var today = affinity.Day == day ? affinity.DayPoints : 0;
        var checkedIn = affinity.CheckInDay == day;
        long levelAt = 0;
        long? nextAt = null;
        if (_rules.Levels.Count > 0)
        {
            levelAt = _rules.Levels[level - 1].Affinity;
            if (level < _rules.Levels.Count) nextAt = _rules.Levels[level].Affinity;
        }
        var message = new DuoMessage(partner, affinity.Affinity, level, LevelName(level), levelAt, nextAt, today, cap, checkedIn, unlocks, 0);
        return (message, string.Create(CultureInfo.InvariantCulture,
            $"{bond.Id}|{affinity.Affinity}|{level}|{today}|{checkedIn}|{partner.Name}|{partner.Id}|{partner.Map}|{partner.Dead}|{Ended(teleportAt, clock)}|{Ended(reviveAt, clock)}"));
    }

    /// <summary>A cooldown's end for the mark: its time while it runs, 0 once it is over (so its end is told once, and then not again).</summary>
    private static long Ended(long readyAt, long clock) => readyAt > clock ? readyAt : 0;

    private string? LevelName(int level) => level >= 1 && level <= _rules.Levels.Count ? _rules.Levels[level - 1].Name : null;

    /// <summary>The roster learns both sides of <paramref name="bond"/> as they are now: who plays here, and the level. Under the gate.</summary>
    private void Views(Bond bond)
    {
        _members.TryGetValue(bond.A, out var a);
        _members.TryGetValue(bond.B, out var b);
        if (a is not null) _roster.Set(a.Entity, new DuoView(bond.Id, a.Key, b?.Entity, bond.Level));
        if (b is not null) _roster.Set(b.Entity, new DuoView(bond.Id, b.Key, a?.Entity, bond.Level));
    }

    // ---- helpers -----------------------------------------------------------------------------------------------------------------------------

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// The key a character's card and bond are kept under: its permanent id; for a dev login (no stored character) one made from its name, on a store that keeps
    /// such characters (memory), and none on one that does not (the database).
    /// </summary>
    private Guid? KeyOf(ChatPeer peer)
    {
        if (peer.CharacterId is { } id) return id;
        if (!_store.KeepsUnsavedCharacters || ChatNames.Key(peer.Name) is not { } name) return null;
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("dev:" + name)).AsSpan(0, 16));   // not a secret: only a stable id for a name
    }

    /// <summary>How long <paramref name="member"/> still waits before a new bond, in milliseconds; 0 when it may bond.</summary>
    private long WaitMs(Member member, DateTime now) =>
        member.UnbondedAt is { } at && _rules.RebondCooldownMs > 0 ? Math.Max(0, (long)(at.AddMilliseconds(_rules.RebondCooldownMs) - now).TotalMilliseconds) : 0;

    private static long Seconds(long ms) => Math.Max(1, (ms + 999) / 1000);

    private DuoAskedMessage AskedOf(Ask ask) => new(ask.FromEntity.Value, ask.FromName, Math.Max(1, (long)Math.Ceiling((ask.ExpiresAt - Now).TotalSeconds)));

    private Bond BondOf(DuoBondRecord record)
    {
        var bond = new Bond(record.Id, record.A, record.AName, record.B, record.BName);
        bond.Take(record, DuoRules.LevelOf(_rules, record.Affinity));
        return bond;
    }

    private static DuoOptionRecord[] Options(IReadOnlyList<DuoOptionDef> options) => options.Select(o => new DuoOptionRecord(o.Id, o.Name)).ToArray();

    /// <summary>Posts what was decided, after the gate is let go: to characters that play now.</summary>
    private void Send(Outbox outbox)
    {
        foreach (var (to, message) in outbox.Items)
            if (_directory.Playing(to) is { } peer) peer.Sink.Post(message, ProtocolJson.ToBytes(message));
    }

    private sealed class Member(Guid key, EntityId entity, string name)
    {
        public Guid Key { get; } = key;
        public EntityId Entity { get; } = entity;
        public string Name { get; } = name;
        public DuoCardRecord Card { get; set; } = DuoRules.EmptyCard;
        public DateTime? UnbondedAt { get; set; }
        public long Bond { get; set; }
        public string? Sent { get; set; }
    }

    private sealed class Bond(long id, Guid a, string aName, Guid b, string bName)
    {
        public long Id { get; } = id;
        public Guid A { get; } = a;
        public Guid B { get; } = b;
        public DuoAffinity Affinity { get; } = new();
        public int Level { get; private set; } = 1;

        public Guid Other(Guid me) => me == A ? B : A;

        public string NameOf(Guid who) => who == A ? aName : bName;

        public void Take(DuoBondRecord record, int level)
        {
            Affinity.Affinity = record.Affinity;
            Affinity.Day = record.Day;
            Affinity.DayPoints = record.DayPoints;
            Affinity.CheckInDay = record.CheckInDay;
            Level = level;
        }
    }

    private sealed record Ask(Guid From, EntityId FromEntity, string FromName, Guid To, EntityId ToEntity, string ToName, DateTime ExpiresAt);

    private sealed class Outbox
    {
        public List<(EntityId To, ServerMessage Message)> Items { get; } = new();

        public void Add(EntityId to, ServerMessage message) => Items.Add((to, message));

        public void Refuse(EntityId to, string intent, string reason, long? retryAfter = null, string? name = null) =>
            Items.Add((to, new DuoRefusedMessage(intent, reason, retryAfter, name)));
    }
}
