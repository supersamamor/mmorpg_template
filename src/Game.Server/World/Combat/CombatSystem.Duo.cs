using Game.Server.World.Effects;

namespace Game.Server.World.Combat;

// Duo skills (T-1019): the duo system decides who may use one on whom (the bond, its level, the cooldown, the range); combat only runs the skill's effects,
// because effects run through the one effect runner (hard rule 7: it hears DuoSkillRequested on the bus).
public sealed partial class CombatSystem
{
    private List<Duo.DuoSkillRequested> _duoSkills = new();
    private List<Duo.DuoSkillRequested> _duoSkillsRunning = new();

    /// <summary>
    /// What the duo system asked for last tick, in the order it asked: the skill's effects at level 1 with the asker as caster and its partner as target, dead or
    /// alive (a <c>revive</c> needs it dead). The caster must still be alive here and the target here; the skill costs no SP and has no cast time (the bond's own
    /// cooldown paces it). Observers see it as any skill (<c>SkillUsed</c>).
    /// </summary>
    private void ResolveDuoSkills(TickContext context)
    {
        if (_duoSkills.Count == 0) return;
        (_duoSkills, _duoSkillsRunning) = (_duoSkillsRunning, _duoSkills);
        try
        {
            for (var i = 0; i < _duoSkillsRunning.Count; i++)
            {
                var request = _duoSkillsRunning[i];
                if (!_combatants.TryGetValue(request.Caster.Value, out var caster) || caster.Entity.Dead) continue;
                if (!_combatants.TryGetValue(request.Target.Value, out var partner) || !_content.Effects.TryGetSkill(request.SkillId, out var skill)) continue;
                if (partner.Entity.Side != caster.Entity.Side) continue;   // T-1026: a duo's skill does not cross teams
                // T-1105: the caster is marked while its effects run, so a hidden zone it places keeps this use off the wire (its hits still name no skill here).
                (_runningCaster, _runningPlacedHidden) = (request.Caster.Value, false);
                bool placedHidden;
                try
                {
                    _runner!.Run(skill.Effects, ActorOf(caster), request.Target.Value, null, 1);
                }
                finally
                {
                    placedHidden = _runningPlacedHidden;
                    (_runningCaster, _runningPlacedHidden) = (0, false);
                }
                SkillsUsed++;
                context.Publish(new SkillUsed(request.Caster, request.SkillId, 1, request.Target, null) { PlacedHiddenZone = placedHidden });
            }
        }
        finally
        {
            _duoSkillsRunning.Clear();
        }
    }
}
