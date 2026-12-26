using System;
using System.Collections.Generic;
using Game.Client.Core.Combat;
using Game.Shared.Protocol;
using Game.Shared.World;

namespace Game.Client.Core.World;

/// <summary>
/// The client's picture of the world: it applies snapshots and deltas on the main thread, and Godot nodes only read it (CLAUDE.md rule 1:
/// nothing here decides anything). Time comes in as a parameter, in seconds, from a clock the caller owns.
/// </summary>
public sealed class WorldView
{
    private readonly ClientConfig _config;
    private readonly Dictionary<long, EntityView> _byId = new Dictionary<long, EntityView>();
    private readonly List<EntityView> _entities = new List<EntityView>();
    private readonly List<EntityView> _removed = new List<EntityView>();
    private readonly Stack<EntityView> _pool = new Stack<EntityView>();
    private readonly HashSet<long> _seen = new HashSet<long>();
    private readonly List<CastBar> _casts = new List<CastBar>();
    private readonly List<GroundZoneMark> _zones = new List<GroundZoneMark>();   // T-1081, by arrival
    private double _renderDelay;
    private double _lastAdvance = double.NaN;
    private readonly MovePrediction _prediction = new MovePrediction();
    private double _predictedSpeed;
    private long _predictedTarget;

    // T-1063: the predicted walk keeps this many steps queued ahead, so the corner between two of them is known before it is drawn (T-1062).
    private const int PredictedStepsAhead = 3;

    /// <summary>Creates an empty view. The render delay is 0 until <c>welcome</c> gives the tick rate.</summary>
    public WorldView(ClientConfig config)
    {
        _config = config;
        Combat = new CombatTimeline(this, config);
    }

    /// <summary>Hits turned into timed presentation. Subscribe to <see cref="CombatTimeline.Impact"/> for the moment each one lands.</summary>
    public CombatTimeline Combat { get; }

    /// <summary>The current map id, or null before the first <c>welcome</c>.</summary>
    public string? MapId { get; private set; }

    /// <summary>The client's own entity id.</summary>
    public long OwnId { get; private set; }

    /// <summary>The last tick received.</summary>
    public long Tick { get; private set; }

    /// <summary>How far behind the newest data the view renders, in seconds.</summary>
    public double RenderDelay => _renderDelay;

    /// <summary>Own exact HP and SP, or null before the first ones arrive.</summary>
    public VitalsRecord? Vitals { get; private set; }

    /// <summary>Own levels and EXP, or null before the first ones arrive.</summary>
    public ExpMessage? Exp { get; private set; }

    /// <summary>Counts changes to <see cref="Vitals"/> and <see cref="Exp"/>, so a HUD redraws only on a change.</summary>
    public int StatsVersion { get; private set; }

    /// <summary>Every entity in view, in no particular order. Index it in per-frame code, so nothing allocates an enumerator.</summary>
    public IReadOnlyList<EntityView> Entities => _entities;

    /// <summary>The cast bars open now (T-502): any caster in view, the own character included, in the order they started.</summary>
    public IReadOnlyList<CastBar> Casts => _casts;

    /// <summary>Counts changes to <see cref="Casts"/> (a bar opened or closed).</summary>
    public int CastVersion { get; private set; }

    /// <summary>
    /// T-1081: the ground zones in view (puddles, traps, fields), and those fading out after the server said they are gone, in the order they arrived. A hidden
    /// zone is never among them: the server does not send it.
    /// </summary>
    public IReadOnlyList<GroundZoneMark> Zones => _zones;

    /// <summary>Counts changes to <see cref="Zones"/> (a zone came, was said gone, or was dropped).</summary>
    public int ZoneVersion { get; private set; }

    /// <summary>Entities that left the view since <see cref="ClearRemoved"/>; the presenter releases their visuals.</summary>
    public IReadOnlyList<EntityView> Removed => _removed;

    /// <summary>The client's own entity, or null if not in view yet.</summary>
    public EntityView? Own => _byId.TryGetValue(OwnId, out var own) ? own : null;

    /// <summary>T-1063: true while the own character is drawn walking a predicted route (see <see cref="PredictWalk"/>).</summary>
    public bool Predicting => _prediction.Active;

    /// <summary>T-1063: the predicted route (the cell it starts from, then each cell), empty when nothing is predicted. For tests and measuring.</summary>
    public System.Collections.Generic.IReadOnlyList<GridCell> PredictedRoute => _prediction.Route;

    /// <summary>T-1063: predicted walks that ended in a correction (the server did something else), for measuring.</summary>
    public int PredictionCorrections { get; private set; }

    /// <summary>
    /// T-1063: draws the own character walking to <paramref name="goal"/> at once, at <paramref name="speed"/> cells per second, on the path the server's own
    /// search finds on <paramref name="grid"/> (the client's copy of the map's walkable cells), instead of waiting for the server's steps. With
    /// <paramref name="reach"/> above 0 (an attack on <paramref name="target"/>) the walk ends within that many cells of the goal. The server's steps then
    /// confirm it, or it heads for the server's position (glide, snap beyond <c>snap_distance_cells</c>). False when nothing is predicted (no own character, dead,
    /// no speed, another map, no path or already in reach); a walk predicted before is then handed back to the server's steps. Nothing is sent: the caller
    /// sent the order.
    /// </summary>
    public bool PredictWalk(MapGrid grid, GridCell goal, double speed, PathLimits limits, double now, int reach = 0, long target = 0)
    {
        if (Own is not { } own) return false;
        if (own.Dead || !(speed > 0) || grid.MapId != MapId
            || _prediction.Start(grid, own.DrawnCell, goal, limits, now, reach) != PathStatus.Found || !_prediction.Active)
        {
            _prediction.Cancel();
            if (own.Predicting) EndPrediction(own, now, correct: true);
            return false;
        }
        _prediction.KnowServerCell(own.Cell, own.Next);
        _predictedSpeed = speed;
        _predictedTarget = target;
        own.BeginPrediction(now, speed);
        FeedPrediction(own, now);
        return true;
    }

    /// <summary>
    /// T-1064: where a held direction's walk is now, for the next cells it asks for: the cell the predicted drawing is heading to (or stands on); without a
    /// prediction, the cell the server walks to (or stands on). Null without an own character.
    /// </summary>
    public GridCell? SteerFrom => Own is not { } own ? null : own.Predicting ? own.DrawnCell : own.Next ?? own.Cell;

    /// <summary>
    /// T-1064: a held direction was let go. A predicted walk stops on the cell it is drawn heading to (the step being walked is finished, the rest dropped) and
    /// that cell is returned, for the <c>move</c> that stops the server there too. Without a prediction it is the cell the server walks to, or stands on: the
    /// drawing follows the server's stop. Null without an own character.
    /// </summary>
    public GridCell? PredictStop(double now)
    {
        if (Own is not { } own) return null;
        if (!own.Predicting || !_prediction.Active) return own.Next ?? own.Cell;
        var cell = own.DrawnCell;
        if (own.IsWalking && _prediction.StopAt(cell, now)) own.BeginPrediction(now, _predictedSpeed);
        return cell;
    }

    /// <summary>T-1063: the server refused a move to <paramref name="cell"/>: a predicted walk to that cell heads back to the server's position.</summary>
    public void RefusedMove(GridCell? cell, double now)
    {
        if (_prediction.OnRefused(cell) == PredictionVerdict.Differs && Own is { } own) EndPrediction(own, now, correct: true);
    }

    /// <summary>T-1063: the server refused or ended the attack on <paramref name="target"/>: a predicted walk toward it heads back to the server's position.</summary>
    public void RefusedAttack(long target, double now)
    {
        if (_prediction.Active && _predictedTarget != 0 && _predictedTarget == target && Own is { } own) EndPrediction(own, now, correct: true);
    }

    /// <summary>
    /// T-1063: the own character swings at <paramref name="target"/> now (a tap on a monster within reach; look only). The server's first swing at it within
    /// <c>predicted_swing_seconds</c> is not played again; its hit and numbers land as the server says.
    /// </summary>
    public void PredictSwing(long target, double now)
    {
        if (Own is not { } own || own.Dead) return;
        own.MarkAttack();
        Combat.ExpectSwing(own.Id, target, now + _config.PredictedSwingSeconds);
    }

    /// <summary>One entity in view, or null.</summary>
    public EntityView? Find(long id) => _byId.TryGetValue(id, out var entity) ? entity : null;

    /// <summary><c>welcome</c>: own id, the map (§10 step 3: load it if it changed) and the render delay from <c>tick_rate</c>.</summary>
    public void ApplyWelcome(WelcomeMessage welcome)
    {
        OwnId = welcome.Id;
        MapId = welcome.MapId;
        _renderDelay = welcome.TickRate > 0 ? _config.RenderDelayTicks / welcome.TickRate : 0;
    }

    /// <summary><c>snapshot</c>: replaces the view. A new map id means the character changed maps.</summary>
    public void ApplySnapshot(SnapshotMessage snapshot, double now)
    {
        var sameMap = MapId == snapshot.MapId;
        Tick = snapshot.Tick;
        OwnId = snapshot.Id;
        MapId = snapshot.MapId;
        Combat.Clear(snapshot.Tick); // a snapshot is state, not history (ADR-002 row 101): pending hits are not replayed after it
        _prediction.Cancel();        // T-1063: and the own character stands where it says (the entity is placed anew below)
        _seen.Clear();
        for (var i = 0; i < snapshot.Entities.Count; i++)
        {
            var record = snapshot.Entities[i];
            _seen.Add(record.Id);
            AddOrReset(record, now);
        }
        for (var i = _entities.Count - 1; i >= 0; i--)
            if (!_seen.Contains(_entities[i].Id)) Remove(_entities[i].Id);
        if (_casts.Count > 0)
        {
            for (var i = 0; i < _casts.Count; i++)
                if (Find(_casts[i].Caster) is { } caster) caster.CastSkill = null;
            _casts.Clear();   // a snapshot is state, not history: casts under way are not told again
            CastVersion++;
        }
        if (snapshot.Vitals is { } vitals) SetVitals(vitals);
        ReplaceZones(snapshot.Zones, sameMap, now);
    }

    /// <summary><c>delta</c>: one tick's changes. Appeared, then changed, then disappeared, so an id in both lists ends up gone. A change to an unknown id is ignored.</summary>
    public void ApplyDelta(DeltaMessage delta, double now)
    {
        Tick = delta.Tick;
        for (var i = 0; i < delta.Appeared.Count; i++) AddOrReset(delta.Appeared[i], now);
        for (var i = 0; i < delta.Changed.Count; i++)
        {
            var change = delta.Changed[i];
            if (_byId.TryGetValue(change.Id, out var entity))
            {
                entity.Apply(change, now, _renderDelay, _config.SnapDistanceCells, _config.GlideCellsPerSecond, _config.CornerRadiusCells);
                if (entity.Predicting) Compare(entity, change, now);
                if ((change.Fields & ChangedFields.Dead) != 0 && entity.Dead) CloseCast(change.Id);
                if ((change.Fields & ChangedFields.Dead) != 0 && entity.Dead) entity.DelayDeath(Combat.LatestImpactOn(entity.Id, 0)); // the death waits for the killing blow
            }
        }
        for (var i = 0; i < delta.Disappeared.Count; i++) Remove(delta.Disappeared[i]);
        if (delta.Casts is { Count: > 0 } casts)
            for (var i = 0; i < casts.Count; i++) OpenCast(casts[i], now);
        if (delta.CastEnds is { Count: > 0 } ends)
            for (var i = 0; i < ends.Count; i++) CloseCast(ends[i].Caster);
        if (delta.Vitals is { } vitals) SetVitals(vitals);
        if (delta.Zones is { Count: > 0 } zones)
            for (var i = 0; i < zones.Count; i++) AddZone(zones[i], now);
        if (delta.ZonesGone is { Count: > 0 } zonesGone)
            for (var i = 0; i < zonesGone.Count; i++) ZoneGone(zonesGone[i], now);
    }

    /// <summary>
    /// A delta's <c>hits</c>: each swings its attacker when render time reaches this moment and lands after the attacker's impact delay (<see cref="Combat"/>).
    /// Visual only; the outcome was decided by the server. Entities that are not in view are ignored. <paramref name="tick"/> is the delta's tick; a tick that is
    /// not newer than the last is a duplicate and shows nothing. Below 0 means unknown.
    /// </summary>
    public void ApplyHits(IReadOnlyList<HitRecord> hits, double now, long tick = -1) => Combat.Apply(hits, now, tick);

    /// <summary>
    /// T-1092: a delta's <c>uses</c> (skills used in view that hit nothing): each shows when render time reaches it (<see cref="CombatTimeline.Used"/>). Visual only.
    /// A tick not newer than the last is a duplicate and shows nothing; below 0 means unknown.
    /// </summary>
    public void ApplyUses(IReadOnlyList<UseRecord> uses, double now, long tick = -1) => Combat.ApplyUses(uses, now, tick);

    /// <summary><c>exp</c>: own levels and EXP.</summary>
    public void ApplyExp(ExpMessage exp)
    {
        Exp = exp;
        StatsVersion++;
    }

    /// <summary>Moves every drawn entity to the render time. Allocates nothing. True if anything moved.</summary>
    public bool Advance(double now)
    {
        var dt = double.IsNaN(_lastAdvance) ? 0 : Math.Max(0, now - _lastAdvance);
        _lastAdvance = now;
        var renderTime = now - _renderDelay;
        var turnRate = _config.TurnDegreesPerSecond * Math.PI / 180;
        var moved = false;
        if (_prediction.Active) GuardPrediction(now);
        for (var i = 0; i < _entities.Count; i++)
        {
            var entity = _entities[i];
            entity.Advance(now, entity.Predicting ? now : renderTime, dt, turnRate);   // T-1063: a predicted walk is drawn with no render delay
            moved |= entity.PoseDirty;
        }
        if (_prediction.Active && Own is { Predicting: true } own && _prediction.ServerArrived && _prediction.AllTaken && !own.IsWalking)
        {
            EndPrediction(own, now, correct: false);   // drawn on the cell the server stopped on: back to the server's steps
        }
        Combat.Advance(now);
        DropFinishedZones(now);
        return moved;
    }

    /// <summary>T-1063: a server change of the own character while its walk is predicted: does it agree?</summary>
    private void Compare(EntityView own, ChangeRecord change, double now)
    {
        if ((change.Fields & ChangedFields.Speed) != 0 && change.Speed > 0) _predictedSpeed = change.Speed;   // the server's walk speed, from now on
        if ((change.Fields & ChangedFields.Dead) != 0 && own.Dead)
        {
            EndPrediction(own, now, correct: true);
            return;
        }
        if ((change.Fields & (ChangedFields.Cell | ChangedFields.Next)) == 0) return;
        if (_prediction.OnServerMove(own.Cell, own.Next) == PredictionVerdict.Differs) EndPrediction(own, now, correct: true);
    }

    /// <summary>T-1063: ends a prediction the server never took, or whose character is gone, and keeps the predicted steps queued ahead.</summary>
    private void GuardPrediction(double now)
    {
        if (Own is not { Predicting: true } own)
        {
            _prediction.Cancel();
            return;
        }
        if (_prediction.Expired(now, _config.PredictionConfirmSeconds))
        {
            EndPrediction(own, now, correct: true);
            return;
        }
        FeedPrediction(own, now);
    }

    private void FeedPrediction(EntityView own, double now)
    {
        while (own.QueuedSteps < PredictedStepsAhead && _prediction.TryTakeNext(out var cell))
            own.QueuePredicted(cell, _predictedSpeed, now, _config.CornerRadiusCells);
    }

    private void EndPrediction(EntityView own, double now, bool correct)
    {
        _prediction.Cancel();
        _predictedTarget = 0;
        if (correct) PredictionCorrections++;
        own.EndPrediction(now, _renderDelay, _config.SnapDistanceCells, _config.GlideCellsPerSecond, _config.CornerRadiusCells, correct);
    }

    /// <summary>Hands the removed entities back to the pool once the presenter has released their visuals.</summary>
    public void ClearRemoved()
    {
        for (var i = 0; i < _removed.Count; i++)
        {
            _removed[i].Visual = null;
            _pool.Push(_removed[i]);
        }
        _removed.Clear();
    }

    /// <summary>Forgets everything (a new login).</summary>
    public void Reset()
    {
        _prediction.Cancel();
        for (var i = _entities.Count - 1; i >= 0; i--) Remove(_entities[i].Id);
        _casts.Clear();
        CastVersion++;
        _zones.Clear();
        ZoneVersion++;
        MapId = null;
        OwnId = 0;
        Tick = 0;
        Vitals = null;
        Exp = null;
        StatsVersion++;
    }

    private void AddOrReset(EntityRecord record, double now)
    {
        if (!_byId.TryGetValue(record.Id, out var entity))
        {
            entity = _pool.Count > 0 ? _pool.Pop() : new EntityView();
            _byId[record.Id] = entity;
            _entities.Add(entity);
        }
        entity.Reset(record, now, _renderDelay);
    }

    private void Remove(long id)
    {
        if (!_byId.TryGetValue(id, out var entity)) return;
        CloseCast(id);
        _byId.Remove(id);
        var index = _entities.IndexOf(entity);
        _entities[index] = _entities[_entities.Count - 1];
        _entities.RemoveAt(_entities.Count - 1);
        _removed.Add(entity);
    }

    private void OpenCast(CastRecord record, double now)
    {
        CloseCast(record.Caster);
        _casts.Add(new CastBar(record.Caster, record.Skill, now, record.Ms / 1000.0));
        if (Find(record.Caster) is { } caster) caster.CastSkill = record.Skill;   // T-1090: its model holds the skill's animation while the bar runs
        CastVersion++;
    }

    private void CloseCast(long caster)
    {
        for (var i = 0; i < _casts.Count; i++)
        {
            if (_casts[i].Caster != caster) continue;
            _casts.RemoveAt(i);
            if (Find(caster) is { } entity) entity.CastSkill = null;
            CastVersion++;
            return;
        }
    }

    /// <summary>T-1081: a snapshot's zones replace the view's. On the same map a zone still in view keeps its mark (no new fade-in, no second vfx).</summary>
    private void ReplaceZones(IReadOnlyList<ZoneRecord>? zones, bool sameMap, double now)
    {
        if (_zones.Count == 0 && (zones is null || zones.Count == 0)) return;
        for (var i = _zones.Count - 1; i >= 0; i--)
        {
            var keep = false;
            if (sameMap && zones is not null && _zones[i].GoneAt is null)
                for (var j = 0; j < zones.Count && !keep; j++) keep = zones[j].Id == _zones[i].Id;
            if (!keep) _zones.RemoveAt(i);
        }
        if (zones is not null)
            for (var i = 0; i < zones.Count; i++) AddZone(zones[i], now);
        ZoneVersion++;
    }

    private void AddZone(ZoneRecord record, double now)
    {
        if (FindZone(record.Id) is { GoneAt: null }) return;   // told twice: the first one stands
        RemoveZone(record.Id);   // one fading out under the same id (it left view and came back): the new one replaces it
        _zones.Add(new GroundZoneMark(record, now));
        ZoneVersion++;
    }

    private void ZoneGone(long id, double now)
    {
        if (FindZone(id) is not { } zone) return;
        zone.Gone(now);
        ZoneVersion++;
    }

    private GroundZoneMark? FindZone(long id)
    {
        for (var i = 0; i < _zones.Count; i++)
            if (_zones[i].Id == id) return _zones[i];
        return null;
    }

    private void RemoveZone(long id)
    {
        for (var i = 0; i < _zones.Count; i++)
        {
            if (_zones[i].Id != id) continue;
            _zones.RemoveAt(i);
            return;
        }
    }

    /// <summary>Drops the marks that faded out. Allocates nothing.</summary>
    private void DropFinishedZones(double now)
    {
        for (var i = _zones.Count - 1; i >= 0; i--)
        {
            if (!_zones[i].Finished(now)) continue;
            _zones.RemoveAt(i);
            ZoneVersion++;
        }
    }

    private void SetVitals(VitalsRecord vitals)
    {
        Vitals = vitals;
        StatsVersion++;
    }
}

/// <summary>A cast under way (T-502): who, which skill, when it began on the view clock and how long it takes.</summary>
public sealed class CastBar
{
    /// <summary>Creates a bar that began at <paramref name="start"/> and lasts <paramref name="seconds"/>.</summary>
    public CastBar(long caster, string skill, double start, double seconds)
    {
        Caster = caster;
        Skill = skill;
        Start = start;
        Seconds = seconds;
    }

    /// <summary>The caster's entity id.</summary>
    public long Caster { get; }

    /// <summary>The skill being cast.</summary>
    public string Skill { get; }

    /// <summary>When the cast began, on the view clock.</summary>
    public double Start { get; }

    /// <summary>The cast time in seconds (the server's, so it already includes the caster's cast time modifier).</summary>
    public double Seconds { get; }

    /// <summary>How far along it is at view time <paramref name="now"/>, 0 to 1.</summary>
    public double Fraction(double now) => Seconds <= 0 ? 1 : Math.Clamp((now - Start) / Seconds, 0, 1);
}
