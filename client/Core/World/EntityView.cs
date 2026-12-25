using System;
using System.Collections.Generic;
using Game.Shared.Protocol;
using Game.Shared.World;

namespace Game.Client.Core.World;

/// <summary>
/// One entity as the client knows it (the last record and changes the server sent), plus where it is drawn now. Walking is a short
/// queue of timed steps in a fixed array, so advancing allocates nothing. Every step comes from the server, except the own character's predicted walk (T-1063):
/// while <see cref="Predicting"/>, <c>WorldView</c> queues the predicted cells with no render delay and the server's steps only move <see cref="Cell"/> and <see cref="Next"/>.
/// Where two walked steps follow on with no gap the corner between them is drawn as a curve (<see cref="CornerTurn"/>, T-1062), and a walker faces the way
/// it is drawn moving, so a path through the grid looks like one continuous walk instead of a zig-zag. A stop still lands on the cell's centre.
/// </summary>
public sealed class EntityView
{
    private const int StepCapacity = 6;

    private readonly Step[] _steps = new Step[StepCapacity];
    private int _stepCount;
    private double _targetYaw;
    private double _facingYaw;
    private double _deathAt = double.NaN;

    /// <summary>Entity id.</summary>
    public long Id { get; private set; }

    /// <summary>An <see cref="EntityKinds"/> term.</summary>
    public string Kind { get; private set; } = string.Empty;

    /// <summary>The content id to look up in the bundle, or null.</summary>
    public string? DisplayKey { get; private set; }

    /// <summary>The last cell it reached.</summary>
    public GridCell Cell { get; private set; }

    /// <summary>The cell it is walking to, or null.</summary>
    public GridCell? Next { get; private set; }

    /// <summary>Cells per second while walking.</summary>
    public double Speed { get; private set; }

    /// <summary>HP fraction 0–1, or null for an entity without HP.</summary>
    public double? Hp { get; private set; }

    /// <summary>Counts every change to <see cref="Hp"/> (and each time the entity is placed), so a target frame redraws its bar only when the fraction moved.</summary>
    public int HpVersion { get; private set; }

    /// <summary>True while dead, as the server says. The picture waits for the killing blow: see <see cref="DeadShown"/>.</summary>
    public bool Dead { get; private set; }

    /// <summary>True once the death is on screen: the server said dead and the last pending hit on this entity has landed (at once for an entity that appears dead).</summary>
    public bool DeadShown { get; private set; }

    /// <summary>Set the moment <see cref="DeadShown"/> goes up from a death seen live; the presenter plays the death effect and clears it.</summary>
    public bool DeathFxPending { get; set; }

    /// <summary>A ground item's quantity.</summary>
    public int Quantity { get; private set; }

    /// <summary>A ground item: this client may pick it up now.</summary>
    public bool Mine { get; private set; }

    /// <summary>A player: the weapon type it holds (<c>unarmed</c> for none), as the server says; null for every other kind.</summary>
    public string? Weapon { get; private set; }

    /// <summary>A player: the item ids it wears that have a worn visual (look each one up in the bundle); empty for none and for other kinds.</summary>
    public IReadOnlyList<string> Worn { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// A player: its looks as ids (T-705), from the snapshot or appeared entry that introduced it; fixed until it leaves view (a change never carries it). Null for every other kind. An id
    /// the bundle does not have is kept as it is; <c>AppearanceCatalog</c> draws the default for it.
    /// </summary>
    public AppearanceRecord? Appearance { get; private set; }

    /// <summary>A player: the outfits it shows by slot (T-708), as the server says; empty for none and for other kinds. A new list means a change.</summary>
    public IReadOnlyList<ShownOutfit> Outfit { get; private set; } = Array.Empty<ShownOutfit>();

    /// <summary>A player with an open vending stall (T-1024): its sign, a "Stall signs" term; null otherwise.</summary>
    public string? Stall { get; private set; }

    /// <summary>
    /// A monster: how many of its phases have begun in this fight (T-1046), 1 for the first, as the server says; 0 for none and for every other kind. A client
    /// that comes into view of a boss mid-fight gets the number with the record.
    /// </summary>
    public int Phase { get; private set; }

    /// <summary>Counts every change to <see cref="Phase"/> (and each time the entity is placed), so the boss frame redraws its phase marks only then.</summary>
    public int PhaseVersion { get; private set; }

    /// <summary>
    /// Counts the phases that began while this client was watching (T-1046): it goes up when <see cref="Phase"/> rises in a change, never when the entity is
    /// placed and never when the fight starts over. The HUD plays the phase cue when it moves.
    /// </summary>
    public int PhaseBeganCount { get; private set; }

    /// <summary>Counts changes to <see cref="Weapon"/> and <see cref="Worn"/>, so a visual re-dresses only when they changed (T-403).</summary>
    public int LookVersion { get; private set; }

    /// <summary>
    /// Its statuses (T-501), in application order, each with the view-clock time it ends: the server sends the time left only when a status starts,
    /// stacks, is refreshed or ends, and the client counts down itself.
    /// </summary>
    public IReadOnlyList<ShownStatus> Statuses => _statuses;

    /// <summary>Moves whenever <see cref="Statuses"/> changed (the HUD and the markers redraw only then).</summary>
    public int StatusVersion { get; private set; }

    /// <summary>True while some status is a debuff (the marker's colour).</summary>
    public bool HasDebuff { get; private set; }

    /// <summary>Status ids that started on it since the presenter last looked (their vfx plays once); cleared by the presenter.</summary>
    public List<string> StartedStatuses { get; } = new();

    private readonly List<ShownStatus> _statuses = new();

    /// <summary>Drawn position on the X axis, in world units (cell <c>x</c> is centred at <c>x + 0.5</c>).</summary>
    public double X { get; private set; }

    /// <summary>Drawn position on the Z axis, in world units (cell <c>y</c> is centred at <c>y + 0.5</c>).</summary>
    public double Z { get; private set; }

    /// <summary>Drawn rotation around the up axis, in radians: 0 faces north, and it decreases clockwise seen from above.</summary>
    public double Yaw { get; private set; }

    /// <summary>The drawn position or rotation changed since the presenter last cleared this.</summary>
    public bool PoseDirty { get; set; }

    /// <summary>Kind, HP, dead or mine changed since the presenter last cleared this.</summary>
    public bool LookDirty { get; set; }

    /// <summary>Counts the attacks this entity made that have reached render time; a visual plays an attack clip when it goes up.</summary>
    public int AttackCount { get; private set; }

    /// <summary>Counts the hits this entity took that have reached render time; a visual plays a hit clip when it goes up.</summary>
    public int HitCount { get; private set; }

    /// <summary>T-1090: the skill whose cast bar this entity runs now (the view's <c>casts</c>), or null; a visual holds the skill's animation while it runs.</summary>
    public string? CastSkill { get; internal set; }

    /// <summary>The presenter's visual for this entity. Owned by the presenter.</summary>
    public object? Visual { get; set; }

    /// <summary>How tall its model stands, in cells, as the theme scales it (T-1043); 0 until the model is there. Written by the presenter; see <see cref="EntitySizing"/>.</summary>
    public double DisplayHeight { get; set; }

    /// <summary>How wide its model is to each side, in cells (T-1043); 0 until the model is there. Written by the presenter.</summary>
    public double DisplayRadius { get; set; }

    /// <summary>How see-through the presenter draws it right now, 0 to 1 (T-1043: a tall model in front of a character). Written by the presenter.</summary>
    public double SeeThrough { get; set; }

    /// <summary>True while a step is queued or being walked.</summary>
    public bool IsWalking => _stepCount > 0;

    /// <summary>
    /// T-1063: true while this (the own character) is drawn walking a predicted route, at the view clock with no render delay, instead of the server's steps.
    /// <see cref="Cell"/> and <see cref="Next"/> still say what the server last said.
    /// </summary>
    public bool Predicting { get; private set; }

    /// <summary>Steps queued now, the one being walked included.</summary>
    internal int QueuedSteps => _stepCount;

    /// <summary>T-1063: the cell the drawn walk is heading to, or the cell it is drawn on when it stands: where a predicted walk starts from.</summary>
    internal GridCell DrawnCell => _stepCount > 0
        ? new GridCell((int)Math.Floor(_steps[0].ToX), (int)Math.Floor(_steps[0].ToZ))
        : new GridCell((int)Math.Floor(X), (int)Math.Floor(Z));

    internal void Reset(EntityRecord record, double now, double delay)
    {
        DisplayHeight = DisplayRadius = SeeThrough = 0;
        Id = record.Id;
        _stepCount = 0;
        Predicting = false;
        AttackCount = HitCount = 0;
        CastSkill = null;
        _deathAt = double.NaN;
        DeathFxPending = false;
        Kind = record.Kind;
        DisplayKey = record.DisplayKey;
        Cell = record.Cell;
        Next = record.Next;
        Speed = record.Speed;
        Hp = record.Hp;
        HpVersion++;
        Dead = DeadShown = record.Dead;
        Quantity = record.Quantity;
        Mine = record.Mine ?? false;
        Weapon = record.Weapon;
        Worn = record.Worn ?? Array.Empty<string>();
        Appearance = record.Appearance;
        Outfit = record.Outfit ?? Array.Empty<ShownOutfit>();
        Stall = record.Stall;
        Phase = record.Phase;
        PhaseVersion++;
        PhaseBeganCount = 0;
        LookVersion++;
        StartedStatuses.Clear();
        SetStatuses(record.Statuses, now, announce: false);
        X = Center(record.Cell.X);
        Z = Center(record.Cell.Y);
        Yaw = _targetYaw = _facingYaw = YawOf(record.Facing, 0);
        PoseDirty = LookDirty = true;
        // A snapshot catches it somewhere inside the step: start moving right away instead of holding back the render delay.
        if (record.Next is { } next && record.Speed > 0) QueueStep(Center(record.Cell.X), Center(record.Cell.Y), next, record.Speed, now - delay);
    }

    internal void Apply(ChangeRecord change, double now, double delay, double snapDistance, double glideSpeed, double cornerRadius = 0)
    {
        var fields = change.Fields;
        // The server's facing; a walker turns to it once it is drawn standing (while it walks it faces the way it is drawn moving, see Advance).
        if ((fields & ChangedFields.Facing) != 0 && change.Facing is not null && !Predicting) _facingYaw = YawOf(change.Facing, _facingYaw);
        if ((fields & ChangedFields.DisplayKey) != 0) { DisplayKey = change.DisplayKey; LookDirty = true; }
        if ((fields & ChangedFields.Hp) != 0)
        {
            if (Hp != change.Hp) HpVersion++;
            Hp = change.Hp;
            LookDirty = true;
        }
        if ((fields & ChangedFields.Dead) != 0)
        {
            Dead = change.Dead;
            LookDirty = true;
            if (!change.Dead)
            {
                DeadShown = false;
                _deathAt = double.NaN;
            }
            else if (!DeadShown)
            {
                _deathAt = now + delay; // at render time, or later when a hit on it is still to land (WorldView)
            }
        }
        if ((fields & ChangedFields.Mine) != 0) { Mine = change.Mine; LookDirty = true; }
        if ((fields & ChangedFields.Look) != 0)
        {
            Weapon = change.Weapon;
            Worn = change.Worn ?? Array.Empty<string>();
            LookVersion++;
            LookDirty = true;
        }
        if ((fields & ChangedFields.Outfit) != 0)
        {
            Outfit = change.Outfit ?? Array.Empty<ShownOutfit>();
            LookDirty = true;
        }
        if ((fields & ChangedFields.Stall) != 0)
        {
            Stall = change.Stall;
            LookDirty = true;   // the presenter puts the stall beside it, or takes it away
        }
        if ((fields & ChangedFields.Phase) != 0 && change.Phase != Phase)
        {
            if (change.Phase > Phase) PhaseBeganCount++;
            Phase = Math.Max(0, change.Phase);
            PhaseVersion++;
        }
        if ((fields & ChangedFields.Statuses) != 0) SetStatuses(change.Statuses, now, announce: true);
        if ((fields & ChangedFields.Speed) != 0) Speed = change.Speed;

        var moved = (fields & (ChangedFields.Cell | ChangedFields.Next)) != 0;
        if (!moved) return;
        var wasWalking = Next.HasValue;
        if ((fields & ChangedFields.Cell) != 0) Cell = change.Cell;
        if ((fields & ChangedFields.Next) != 0) Next = change.Next;
        if (Predicting) return;   // T-1063: the drawing walks the prediction; WorldView compares the server's step with it

        if (Next is { } next && Speed > 0) StartStep(next, now, delay, snapDistance, wasWalking, cornerRadius);
        else Settle(now, delay, snapDistance, glideSpeed);
    }

    /// <summary>The attack swing starts on screen (<c>CombatTimeline</c> decides when).</summary>
    private void SetStatuses(IReadOnlyList<StatusRecord>? records, double now, bool announce)
    {
        if (announce && records is not null)
        {
            foreach (var record in records)
            {
                var known = false;
                foreach (var shown in _statuses) known |= shown.Id == record.Id;
                if (!known) StartedStatuses.Add(record.Id);
            }
        }
        _statuses.Clear();
        HasDebuff = false;
        if (records is not null)
        {
            foreach (var record in records)
            {
                _statuses.Add(new ShownStatus(record.Id, record.Stacks, now + record.LeftMs / 1000.0, record.Debuff));
                HasDebuff |= record.Debuff;
            }
        }
        StatusVersion++;
        LookDirty = true;
    }

    internal void MarkAttack() => AttackCount++;

    /// <summary>A hit lands on this entity on screen.</summary>
    internal void MarkHit() => HitCount++;

    /// <summary>Delays the death picture until <paramref name="at"/> (view time) if that is later than already planned.</summary>
    internal void DelayDeath(double at)
    {
        if (Dead && !DeadShown && at > _deathAt) _deathAt = at;
    }

    /// <summary>Walks the queue to render time, shows a death whose time came, and turns toward the facing. Allocates nothing.</summary>
    internal void Advance(double now, double renderTime, double dt, double turnRate)
    {
        if (Dead && !DeadShown && now >= _deathAt)
        {
            DeadShown = true;
            DeathFxPending = true;
            LookDirty = true;
            _deathAt = double.NaN;
        }
        if (_stepCount > 0) AdvanceSteps(renderTime);
        if (Predicting && _stepCount > 0 && _steps[0].Walk) _facingYaw = _targetYaw;   // T-1063: it stops facing the way it walked
        if (_stepCount == 0 || !_steps[0].Walk) _targetYaw = _facingYaw;
        if (Yaw != _targetYaw)
        {
            var difference = Math.IEEERemainder(_targetYaw - Yaw, 2 * Math.PI); // the shortest way round
            var turn = turnRate * dt;
            Yaw = Math.Abs(difference) <= turn ? _targetYaw : Yaw + Math.Sign(difference) * turn;
            PoseDirty = true;
        }
    }

    /// <summary>
    /// T-1063: starts drawing a predicted walk at view time <paramref name="now"/>, with no render delay. A step being walked is kept (from where it is drawn to
    /// its cell, at <paramref name="speed"/>), so the walk turns at the next cell instead of in the middle of a step; the steps queued after it are dropped.
    /// </summary>
    internal void BeginPrediction(double now, double speed)
    {
        Predicting = true;
        if (_stepCount == 0) return;
        var toX = _steps[0].ToX;
        var toZ = _steps[0].ToZ;
        var dx = toX - X;
        var dz = toZ - Z;
        var distance = Math.Sqrt(dx * dx + dz * dz);
        if (distance < 1e-9 || !(speed > 0))
        {
            _stepCount = 0;
            return;
        }
        _steps[0] = new Step(X, Z, toX, toZ, now, distance / speed, walk: true);
        _stepCount = 1;
    }

    /// <summary>
    /// T-1063: queues the predicted walk's next cell after the last queued step (with no gap, so the corner between them is rounded as the server's are), or
    /// from where it is drawn when nothing is queued.
    /// </summary>
    internal void QueuePredicted(GridCell to, double speed, double now, double cornerRadius)
    {
        if (!(speed > 0)) return;
        if (_stepCount > 0)
        {
            ref readonly var last = ref _steps[_stepCount - 1];
            QueueStep(last.ToX, last.ToZ, to, speed, Math.Max(last.End, now));
            RoundLastCorner(now, cornerRadius);
            return;
        }
        QueueStep(X, Z, to, speed, now);
    }

    /// <summary>
    /// T-1063: the prediction ends. When it agreed and arrived (<paramref name="correct"/> false) the drawing already stands on the server's cell; otherwise
    /// the predicted steps are dropped and it heads for the server's position from where it is drawn, as any correction does (glide, or snap beyond
    /// <paramref name="snapDistance"/>), and follows the server's steps again with the render delay.
    /// </summary>
    internal void EndPrediction(double now, double delay, double snapDistance, double glideSpeed, double cornerRadius, bool correct)
    {
        if (!Predicting) return;
        Predicting = false;
        if (correct) _stepCount = 0;
        if (Next is { } next && Speed > 0) StartStep(next, now, delay, snapDistance, wasWalking: true, cornerRadius);
        else Settle(now, delay, snapDistance, glideSpeed);
    }

    /// <summary>A new step from <see cref="Cell"/> to <paramref name="next"/> began on the server.</summary>
    private void StartStep(GridCell next, double now, double delay, double snapDistance, bool wasWalking, double cornerRadius)
    {
        var fromX = Center(Cell.X);
        var fromZ = Center(Cell.Y);
        var renderTime = now - delay;
        if (_stepCount > 0 && _steps[_stepCount - 1].ToX == fromX && _steps[_stepCount - 1].ToZ == fromZ)
        {
            // It continues from where the queue ends. Inside a walk it follows on with no gap; a late delta picks up at the render time, so
            // the walker waits at the cell rather than jumps. A step behind schedule is shortened, so a burst of deltas catches up.
            var lastEnd = _steps[_stepCount - 1].End;
            var start = Math.Max(lastEnd, wasWalking ? renderTime : now);
            QueueStep(fromX, fromZ, next, Speed, start, Math.Max(0, start - now));
            RoundLastCorner(renderTime, cornerRadius);
            return;
        }

        var offX = fromX - X;
        var offZ = fromZ - Z;
        if (_stepCount == 0 && offX == 0 && offZ == 0)
        {
            // From rest: the render delay holds it back like everything else.
            QueueStep(fromX, fromZ, next, Speed, wasWalking ? renderTime : now);
            return;
        }

        // The path changed under it (a new order, or a correction): head for the new cell from where it is drawn, without a jump.
        if (Math.Sqrt(offX * offX + offZ * offZ) > snapDistance)
        {
            Snap(fromX, fromZ);
            QueueStep(fromX, fromZ, next, Speed, renderTime);
            return;
        }
        var fromDrawnX = X;
        var fromDrawnZ = Z;
        _stepCount = 0;
        QueueStep(fromDrawnX, fromDrawnZ, next, Speed, renderTime);
    }

    /// <summary>It stopped on <see cref="Cell"/>. Normally the queue already ends there; otherwise it was moved, so glide or snap.</summary>
    private void Settle(double now, double delay, double snapDistance, double glideSpeed)
    {
        var x = Center(Cell.X);
        var z = Center(Cell.Y);
        if (_stepCount > 0 && _steps[_stepCount - 1].ToX == x && _steps[_stepCount - 1].ToZ == z) return;
        if (_stepCount == 0 && X == x && Z == z) return;
        var offX = x - X;
        var offZ = z - Z;
        var distance = Math.Sqrt(offX * offX + offZ * offZ);
        if (distance > snapDistance)
        {
            Snap(x, z);
            return;
        }
        _stepCount = 0;
        var speed = Speed > 0 ? Speed : glideSpeed;
        _steps[0] = new Step(X, Z, x, z, now - delay, distance / speed, walk: false); // a correction (knock-back, pull): it keeps its facing
        _stepCount = 1;
    }

    private void Snap(double x, double z)
    {
        _stepCount = 0;
        X = x;
        Z = z;
        PoseDirty = true;
    }

    /// <summary>Queues a step to a cell; a diagonal is √2 cells long, so it takes √2 as long. <paramref name="behind"/> is taken off its time (never below half).</summary>
    private void QueueStep(double fromX, double fromZ, GridCell to, double speed, double start, double behind = 0)
    {
        var toX = Center(to.X);
        var toZ = Center(to.Y);
        var dx = toX - fromX;
        var dz = toZ - fromZ;
        var duration = Math.Sqrt(dx * dx + dz * dz) / speed;
        duration = Math.Max(duration * 0.5, duration - behind);
        if (_stepCount == StepCapacity)
        {
            Array.Copy(_steps, 1, _steps, 0, StepCapacity - 1);
            _stepCount--;
        }
        _steps[_stepCount++] = new Step(fromX, fromZ, toX, toZ, start, duration, walk: true);
    }

    /// <summary>
    /// Rounds the corner between the last two queued steps when they are walked one straight after the other and render time has not reached the part of
    /// the first step the curve replaces (so the drawn point never jumps onto the curve). A late step, which starts after a wait at the cell, stays sharp.
    /// </summary>
    private void RoundLastCorner(double renderTime, double radius)
    {
        if (radius <= 0 || _stepCount < 2) return;
        ref readonly var before = ref _steps[_stepCount - 2];
        ref readonly var after = ref _steps[_stepCount - 1];
        if (!before.Walk || !after.Walk || before.TurnOut.Set || after.Start != before.End) return;
        if (!CornerTurn.TryCreate(before.FromX, before.FromZ, before.ToX, before.ToZ, after.ToX, after.ToZ, radius, out var turn)) return;
        var turnStart = before.End - turn.InFraction * before.Duration;
        var turnEnd = after.Start + turn.OutFraction * after.Duration;
        if (renderTime > turnStart || turnEnd <= turnStart) return;
        if (before.TurnIn.Set && turnStart < before.TurnIn.End) return; // a step shortened to catch up: its two turns would overlap
        var timed = new TimedTurn(turn, turnStart, turnEnd);
        _steps[_stepCount - 2] = before.WithTurnOut(timed);
        _steps[_stepCount - 1] = after.WithTurnIn(timed);
    }

    private void AdvanceSteps(double renderTime)
    {
        var finished = 0;
        while (finished + 1 < _stepCount && _steps[finished + 1].Start <= renderTime) finished++;
        if (finished > 0)
        {
            Array.Copy(_steps, finished, _steps, 0, _stepCount - finished);
            _stepCount -= finished;
        }

        ref readonly var step = ref _steps[0];
        double x, z;
        double headingX = step.ToX - step.FromX, headingZ = step.ToZ - step.FromZ;
        if (step.TurnIn.Set && renderTime >= step.TurnIn.Start && renderTime < step.TurnIn.End)
        {
            step.TurnIn.Sample(renderTime, out x, out z, out headingX, out headingZ);
        }
        else if (step.TurnOut.Set && _stepCount > 1 && renderTime >= step.TurnOut.Start)
        {
            step.TurnOut.Sample(renderTime, out x, out z, out headingX, out headingZ);
        }
        else if (renderTime <= step.Start)
        {
            x = step.FromX;
            z = step.FromZ;
        }
        else if (renderTime >= step.End)
        {
            x = step.ToX;
            z = step.ToZ;
            if (_stepCount == 1) _stepCount = 0;
        }
        else
        {
            var t = (renderTime - step.Start) / step.Duration;
            x = step.FromX + (step.ToX - step.FromX) * t;
            z = step.FromZ + (step.ToZ - step.FromZ) * t;
        }
        if (x != X || z != Z)
        {
            X = x;
            Z = z;
            PoseDirty = true;
            if (step.Walk && (headingX != 0 || headingZ != 0)) _targetYaw = Math.Atan2(-headingX, -headingZ); // north (−z) is 0, east is −π/2
        }
    }

    private static double Center(int cell) => cell + 0.5;

    /// <summary>The rotation of a <c>Directions</c> term; <paramref name="fallback"/> if the term is unknown.</summary>
    private static double YawOf(string facing, double fallback)
    {
        var index = GridDirection.IndexOf(facing);
        return index < 0 ? fallback : -index * Math.PI / 4;
    }

    private readonly struct Step
    {
        public Step(double fromX, double fromZ, double toX, double toZ, double start, double duration, bool walk)
            : this(fromX, fromZ, toX, toZ, start, duration, walk, default, default)
        {
        }

        private Step(double fromX, double fromZ, double toX, double toZ, double start, double duration, bool walk, TimedTurn turnIn, TimedTurn turnOut)
        {
            FromX = fromX;
            FromZ = fromZ;
            ToX = toX;
            ToZ = toZ;
            Start = start;
            Duration = duration;
            Walk = walk;
            TurnIn = turnIn;
            TurnOut = turnOut;
        }

        public readonly double FromX, FromZ, ToX, ToZ, Start, Duration;

        /// <summary>A walked step (it faces the way it moves); false for a correction's glide.</summary>
        public readonly bool Walk;

        /// <summary>The rounded corner at this step's start, shared with the step before; <see cref="TimedTurn.Set"/> false for none.</summary>
        public readonly TimedTurn TurnIn;

        /// <summary>The rounded corner at this step's end, shared with the step after.</summary>
        public readonly TimedTurn TurnOut;

        public double End => Start + Duration;

        public Step WithTurnOut(TimedTurn turn) => new Step(FromX, FromZ, ToX, ToZ, Start, Duration, Walk, TurnIn, turn);

        public Step WithTurnIn(TimedTurn turn) => new Step(FromX, FromZ, ToX, ToZ, Start, Duration, Walk, turn, TurnOut);
    }

    /// <summary>A <see cref="CornerTurn"/> and the render times the drawn point spends on it.</summary>
    private readonly struct TimedTurn
    {
        public TimedTurn(CornerTurn curve, double start, double end)
        {
            Curve = curve;
            Start = start;
            End = end;
            Set = true;
        }

        public readonly CornerTurn Curve;
        public readonly double Start, End;
        public readonly bool Set;

        public void Sample(double renderTime, out double x, out double z, out double headingX, out double headingZ) =>
            Curve.Sample((renderTime - Start) / (End - Start), out x, out z, out headingX, out headingZ);
    }
}

/// <summary>One status as the client shows it: id (name, icon and vfx come from the bundle), stacks, when it ends on the view clock, debuff or buff.</summary>
public readonly record struct ShownStatus(string Id, int Stacks, double EndsAt, bool Debuff)
{
    /// <summary>Whole seconds left at <paramref name="now"/>, rounded up, never below 0.</summary>
    public int SecondsLeft(double now) => (int)Math.Max(0, Math.Ceiling(EndsAt - now - 1e-9));
}
