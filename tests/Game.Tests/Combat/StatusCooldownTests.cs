using Game.Shared.Effects;

namespace Game.Tests.Combat;

/// <summary>
/// T-1002: the cooldown of a status's <c>on_lethal</c> is kept on the bearer's <see cref="StatusSet"/> by status id, in the map's simulated time, and
/// travels to another map as time left (the same rule as skill cooldowns).
/// </summary>
public class StatusCooldownTests
{
    private const string Id = "status.failover";

    [Fact]
    public void A_cooldown_counts_down_on_the_map_clock_and_is_per_status_id()
    {
        var set = new StatusSet();
        set.LethalCooldownLeftMs(Id, 500).ShouldBe(0);

        set.StartLethalCooldown(Id, 1000, 180_000);

        set.LethalCooldownLeftMs(Id, 1000).ShouldBe(180_000);
        set.LethalCooldownLeftMs(Id, 61_000).ShouldBe(120_000);
        set.LethalCooldownLeftMs(Id, 181_000).ShouldBe(0);
        set.LethalCooldownLeftMs(Id, 500_000).ShouldBe(0);
        set.LethalCooldownLeftMs("status.other", 1000).ShouldBe(0);
    }

    [Fact]
    public void A_cooldown_of_0_is_none()
    {
        var set = new StatusSet();
        set.StartLethalCooldown(Id, 1000, 5000);

        set.StartLethalCooldown(Id, 2000, 0);

        set.LethalCooldownLeftMs(Id, 2000).ShouldBe(0);
    }

    [Fact]
    public void Leaving_a_map_keeps_the_time_left_and_arriving_counts_it_from_the_new_clock()
    {
        var set = new StatusSet();
        set.StartLethalCooldown(Id, 900_000, 180_000);

        set.SuspendCooldowns(960_000);                       // a minute in
        set.LethalCooldownLeftMs(Id, 5).ShouldBe(120_000);   // whatever the clock asked with, while between maps
        set.SuspendCooldowns(999_000);                       // a second call changes nothing
        set.ResumeCooldowns(2000);                           // a map whose clock has only just started

        set.LethalCooldownLeftMs(Id, 2000).ShouldBe(120_000);
        set.LethalCooldownLeftMs(Id, 62_000).ShouldBe(60_000);
        set.LethalCooldownLeftMs(Id, 122_000).ShouldBe(0);
    }

    [Fact]
    public void Arriving_without_having_left_changes_nothing()
    {
        var set = new StatusSet();
        set.StartLethalCooldown(Id, 1000, 5000);

        set.ResumeCooldowns(4000);   // a same-map warp

        set.LethalCooldownLeftMs(Id, 4000).ShouldBe(2000);
    }

    [Fact]
    public void A_cooldown_that_is_over_is_dropped_on_leaving()
    {
        var set = new StatusSet();
        set.StartLethalCooldown(Id, 1000, 5000);

        set.SuspendCooldowns(10_000);
        set.ResumeCooldowns(0);

        set.LethalCooldownLeftMs(Id, 0).ShouldBe(0);
    }

    [Fact]
    public void A_simulated_fight_starting_over_forgets_them()
    {
        var set = new StatusSet();
        set.StartLethalCooldown(Id, 1000, 5000);

        set.ClearCooldowns();

        set.LethalCooldownLeftMs(Id, 1000).ShouldBe(0);
    }
}
