using System;
using System.Globalization;
using System.Text.Json;

namespace Game.Client.Core;

/// <summary>
/// Every client-side number and the server address (ARCHITECTURE §7.2: camera numbers are client config, not content). Values come from
/// <c>client_settings.json</c> and then the command line. No secrets and nothing from content belong here.
/// </summary>
public sealed class ClientConfig
{
    /// <summary>WebSocket URL of the gateway.</summary>
    public string ServerUrl { get; set; } = "ws://127.0.0.1:7780/ws";

    /// <summary>
    /// Whether plain <c>ws://</c> may be used (<see cref="Net.TransportPolicy"/>). False unless the owner of the process says so: the engine start-up sets it from
    /// whether this is a debug build and nothing else does. It has no settings key and no command-line switch, so a <c>client_settings.json</c> or an argument
    /// edited after install cannot turn it on in a release build (ARCHITECTURE §10).
    /// </summary>
    public bool AllowCleartext { get; set; }

    /// <summary>Name for the dev login stub (T-701 replaces it).</summary>
    public string DevName { get; set; } = "dev";

    /// <summary>Where the update screen sends the player; empty shows the message only.</summary>
    public string StoreUrl { get; set; } = string.Empty;

    // ---- connection (ARCHITECTURE §10) ----

    /// <summary>First reconnect delay, in seconds.</summary>
    public double BackoffInitialSeconds { get; set; } = 0.5;

    /// <summary>Longest reconnect delay before jitter, in seconds.</summary>
    public double BackoffCapSeconds { get; set; } = 4;

    /// <summary>Jitter as a share of the delay: 0.25 means ±25%.</summary>
    public double BackoffJitter { get; set; } = 0.25;

    /// <summary>The server's <c>grace-period-ms</c> as seconds. It is server config the protocol does not send, so the client keeps a copy.</summary>
    public double GraceSeconds { get; set; } = 60;

    /// <summary>Added to <see cref="GraceSeconds"/>, because the server may notice a silent client late (its <c>idle-timeout-ms</c>, default 30 s).</summary>
    public double GraceMarginSeconds { get; set; } = 30;

    /// <summary>Time allowed from opening a socket until <c>welcome</c>, in seconds.</summary>
    public double ConnectTimeoutSeconds { get; set; } = 8;

    /// <summary>Seconds between keep-alive pings; below the server's <c>idle-timeout-ms</c>.</summary>
    public double PingIntervalSeconds { get; set; } = 10;

    /// <summary>Silence from the server that counts as a dead socket, in seconds; above <see cref="PingIntervalSeconds"/>.</summary>
    public double SilenceTimeoutSeconds { get; set; } = 25;

    /// <summary>After returning to the foreground, how long a socket that looks open gets to answer a ping, in seconds.</summary>
    public double ForegroundProbeSeconds { get; set; } = 4;

    /// <summary>After <c>bye shutdown</c>, seconds until the next normal login attempt.</summary>
    public double ShutdownRetrySeconds { get; set; } = 30;

    /// <summary>T-820: while the server select shows, its list is asked for again this often (seconds), quietly; and at every return to it.</summary>
    public double WorldListRefreshSeconds { get; set; } = 30;

    /// <summary>Milliseconds the socket thread sleeps between polls.</summary>
    public int SocketPollMs { get; set; } = 15;

    // ---- rendering ----

    /// <summary>Frame cap (§9). 0 means no cap (for measuring headroom only).</summary>
    public int FpsCap { get; set; } = 30;

    /// <summary>How many server ticks the view renders behind what it has received (§10).</summary>
    public double RenderDelayTicks { get; set; } = 2;

    /// <summary>Largest turn per second while facing changes, in degrees.</summary>
    public double TurnDegreesPerSecond { get; set; } = 540;

    /// <summary>A correction longer than this many cells snaps instead of gliding.</summary>
    public double SnapDistanceCells { get; set; } = 4;

    /// <summary>Speed of a correction that glides when the entity has no speed of its own, in cells per second.</summary>
    public double GlideCellsPerSecond { get; set; } = 6;

    /// <summary>
    /// T-1062: how far before and after a corner cell a walk is drawn as a curve, in cells (0 draws sharp corners; at most
    /// <see cref="World.CornerTurn.MaxRadius"/>, which keeps the curve inside the corner's cell). Presentation only.
    /// </summary>
    public double CornerRadiusCells { get; set; } = 0.35;

    /// <summary>
    /// T-1063: the own character starts walking on a tap, on a path the client searches the way the server does, and the server's steps confirm or correct it.
    /// Off (0) draws the own character like everyone else, a render delay behind the server. Presentation only: the server decides where it is either way.
    /// </summary>
    public bool PredictOwnMovement { get; set; } = true;

    /// <summary>T-1063: a predicted walk the server has not confirmed within this many seconds (it did not take the order) glides back to the server's position.</summary>
    public double PredictionConfirmSeconds { get; set; } = 1;

    /// <summary>
    /// T-1063: the longest walk the client predicts, in cells; a longer one is drawn from the server's steps. Below the server's own limit
    /// (<c>balance.yaml</c> <c>movement.max_path_length</c>), so a predicted walk is never one the server refuses for its length.
    /// </summary>
    public int PredictMaxPathCells { get; set; } = 32;

    /// <summary>
    /// T-1063: a tap on a monster within reach swings the own character at once (look only); the server's first swing at that target within this many seconds
    /// is then not played again. Its hit numbers still come from the server.
    /// </summary>
    public double PredictedSwingSeconds { get; set; } = 1;

    // ---- theme and entity visuals (§7.7, §8, §9) ----

    /// <summary>The active theme: the folder under <c>themes/</c> the client draws from. Anything it leaves out comes from <c>default</c>.</summary>
    public string Theme { get; set; } = "default";

    /// <summary>How many characters, nearest first, are drawn at the full level of detail (§9: 8).</summary>
    public int Lod0Count { get; set; } = 8;

    /// <summary>How many animated characters, nearest first, animate at the full rate (§9: 40).</summary>
    public int FullRateAnimatedCount { get; set; } = 40;

    /// <summary>Beyond <see cref="FullRateAnimatedCount"/>, a character animates once every this many frames.</summary>
    public int ReducedAnimationDivisor { get; set; } = 4;

    /// <summary>Most distinct models kept loaded at once; loaded models nobody is showing are dropped oldest first beyond this (bounds memory).</summary>
    public int ModelCacheLimit { get; set; } = 48;

    /// <summary>
    /// Most merged characters (a body with its face, hair, colours and gear, at both levels of detail) kept for reuse (T-706); the least recently used go first. It is
    /// above the 50 entities a client can see, so a crowd of all different looks never merges one twice; characters on screen hold their own meshes whatever it says.
    /// </summary>
    public int LookCacheLimit { get; set; } = 64;

    /// <summary>How fast the creation preview turns by itself, in degrees a second (T-706).</summary>
    public double PreviewTurnDegreesPerSecond { get; set; } = 30;

    /// <summary>How far a drag across the whole preview turns it, in degrees.</summary>
    public double PreviewDragDegrees { get; set; } = 360;

    /// <summary>Draw characters by their own looks (T-706); off draws them by their job's model as before, for measuring.</summary>
    public bool DrawAppearance { get; set; } = true;

    /// <summary>Merge a character's textured parts by the image they draw (T-711); off groups them by texture object as before, so each file's texture is a surface of its own, for measuring.</summary>
    public bool MergeByImage { get; set; } = true;

    /// <summary>Most worn-visual models loaded ahead of need (worn on screen first, then the own bag, T-405); 0 turns the preload off. Their meshes count toward <see cref="ModelCacheLimit"/>.</summary>
    public int GearPreloadLimit { get; set; } = 16;

    /// <summary>How many times a worn piece that failed to load is tried in all before it is drawn as the missing model for good (T-222, ADR-002 row 225).</summary>
    public int PieceLoadAttempts { get; set; } = 3;

    // ---- the storybook toon look (ADR-003, T-222) ----

    /// <summary>Draws with the theme's toon material, outline and environment; off draws the look from before T-222 (for measuring, and a fallback for weak phones).</summary>
    public bool ToonShading { get; set; } = true;

    /// <summary>Characters, monsters and interactable objects within this many cells of the camera target get an outline (ADR-003 point 2); 0 turns outlines off.</summary>
    public double OutlineDistanceCells { get; set; } = 10;

    /// <summary>At most this many, nearest first, get one, so a crowd stays inside the draw-call budget (§9): each outline is one more draw call.</summary>
    public int OutlineMaxCount { get; set; } = 6;

    /// <summary>Most idle instances kept per model for reuse; extra ones are freed.</summary>
    public int PoolIdleLimit { get; set; } = 12;

    /// <summary>Most new model instances created in one frame; the rest wait a frame, so a warp does not hitch.</summary>
    public int InstantiatePerFrame { get; set; } = 6;

    /// <summary>Load every model the bundle names in the background at start, so the first sight of one does not wait on the disk.</summary>
    public bool PreloadModels { get; set; } = true;

    /// <summary>Load on worker threads even with no renderer, which crashes on Godot 4.7.2 (see <c>ModelLoading</c>). Only for checking a new engine version.</summary>
    public bool ThreadedLoadWithoutRenderer { get; set; }

    // ---- camera (§7.2, ADR-002 row 65) ----

    /// <summary>Degrees the fixed camera looks down from the horizon.</summary>
    public double CameraPitchDegrees { get; set; } = 50;

    /// <summary>Vertical field of view, in degrees; the horizontal one follows the screen's aspect.</summary>
    public double CameraFovDegrees { get; set; } = 30;

    /// <summary>Default distance from the player to the camera, in world units.</summary>
    public double CameraDistance { get; set; } = 15;

    /// <summary>Closest zoom.</summary>
    public double CameraDistanceMin { get; set; } = 8;

    /// <summary>Farthest zoom. It keeps the far screen corners inside the 12 cells the AOI always sends.</summary>
    public double CameraDistanceMax { get; set; } = 15.5;

    /// <summary>Distance factor of one scroll wheel notch.</summary>
    public double CameraWheelStep { get; set; } = 1.1;

    /// <summary>
    /// Seconds the camera takes to cover most (about 95%) of the way to a camera zone's distance and back (T-1043, §7.2 "Camera zones"); 0 jumps.
    /// How far it goes is content (the zone's <c>camera_distance_scale</c>); how fast is the client's.
    /// </summary>
    public double CameraZoneSeconds { get; set; } = 0.6;

    /// <summary>
    /// How see-through a tall model becomes while it stands between the camera and a player's character (T-1043, §7.2 "Tall models"): 0 never fades, 1
    /// hides it. The fade itself takes <see cref="CameraZoneSeconds"/>.
    /// </summary>
    public double OccluderFade { get; set; } = 0.65;

    // ---- input ----

    /// <summary>A press that moves farther than this many dp is not a tap (and is a drag).</summary>
    public double TapMaxTravel { get; set; } = 12;

    /// <summary>
    /// Touch target size picking aims for, in dp (§7.4). The platform's own minimum (48 dp Android, 44 pt iOS: <see cref="Ui.TouchTargetRules"/>) always
    /// applies too, and the larger wins.
    /// </summary>
    public double TouchTargetDp { get; set; } = 48;

    /// <summary>A press held this long without moving is a long-press, not a tap, in seconds.</summary>
    public double LongPressSeconds { get; set; } = 0.5;

    /// <summary>Two fingers must change their distance by more than this many dp before it counts as a pinch (finger jitter is not a zoom).</summary>
    public double PinchDeadZone { get; set; } = 8;

    /// <summary>How long the long-press info panel stays, in seconds.</summary>
    public double InfoPanelSeconds { get; set; } = 4;

    // ---- T-1064: walking by a held direction (the virtual stick, a held finger, WASD in desktop builds); ARCHITECTURE §7.3 ----

    /// <summary>The floating stick in the lower left (the player can turn it off in Options; this is the default).</summary>
    public bool JoystickEnabled { get; set; } = true;

    /// <summary>The stick on the right and the skill arc on the left: the whole HUD mirrored, for left-handed play (the player can change it in Options).</summary>
    public bool JoystickSwapSides { get; set; }

    /// <summary>How far the stick's knob travels from its middle, in dp (the ring's radius). Not scaled by the UI size: it is the thumb's reach.</summary>
    public double JoystickRadiusDp { get; set; } = 56;

    /// <summary>The share of the stick's radius the knob must leave the middle by before it walks (0 to 0.9).</summary>
    public double JoystickDeadZone { get; set; } = 0.25;

    /// <summary>How many degrees past the edge of its 45-degree slice a held direction stays, so a thumb between two directions does not flicker (0 to 22.5).</summary>
    public double JoystickHysteresisDegrees { get; set; } = 10;

    /// <summary>How many cells ahead along the held direction a walk asks for (the farthest walkable one up to this many; 2 to 3 keeps it short).</summary>
    public int SteerLookAheadCells { get; set; } = 3;

    /// <summary>The walk asks for the next cells once it is within this many cells of the last one asked for.</summary>
    public int SteerRetargetCells { get; set; } = 1;

    /// <summary>The shortest time between two orders of a held direction, in seconds: the most it sends is one per this (the gateway allows 20 a second).</summary>
    public double SteerMinIntervalSeconds { get; set; } = 0.15;

    /// <summary>A finger held still this long on the ground (or dragged past the tap distance) walks toward itself until it lifts, in seconds.</summary>
    public double HoldMoveSeconds { get; set; } = 0.2;

    /// <summary>A held finger this close to the own character, in cells, gives no direction: it stands.</summary>
    public double HoldDeadZoneCells { get; set; } = 0.6;

    /// <summary>How long the ground tap marker stays when the walk does not end it, in seconds.</summary>
    public double TapMarkerSeconds { get; set; } = 6;

    /// <summary>How long a hit's one-line flash stays, in seconds.</summary>
    public double FlashSeconds { get; set; } = 2.5;

    // ---- combat presentation (T-303, §7.6) ----

    /// <summary>Seconds from the start of an attack swing to its impact when the theme says nothing for the attacker's model or rig.</summary>
    public double ImpactDelaySeconds { get; set; } = 0.2;

    /// <summary>The longest impact delay a theme may ask for, in seconds.</summary>
    public double MaxImpactDelaySeconds { get; set; } = 1;

    /// <summary>A hit still waiting when the clock is this far past its moment (a stall, a resume) is dropped, never replayed, in seconds.</summary>
    public double StaleHitSeconds { get; set; } = 0.5;

    /// <summary>Most floating damage numbers at once; past it the oldest is dropped.</summary>
    public int MaxDamageNumbers { get; set; } = 16;

    /// <summary>How long a damage number floats, in seconds.</summary>
    public double DamageNumberSeconds { get; set; } = 0.9;

    /// <summary>Numbers on one target closer in time than this take different sideways lanes, in seconds.</summary>
    public double DamageNumberLaneSeconds { get; set; } = 0.5;

    /// <summary>Most hit, death and level-up effects playing at once; past it the oldest ends early.</summary>
    public int MaxEffects { get; set; } = 10;

    /// <summary>How long a hit effect plays, in seconds.</summary>
    public double EffectSeconds { get; set; } = 0.35;

    /// <summary>How long a death or level-up effect plays, in seconds.</summary>
    public double LongEffectSeconds { get; set; } = 0.7;

    /// <summary>How long a corpse takes to fade out once it leaves view, in seconds.</summary>
    public double CorpseFadeSeconds { get; set; } = 0.6;

    /// <summary>How long the HUD pulses after a level-up, in seconds.</summary>
    public double LevelUpFlashSeconds { get; set; } = 0.8;

    // ---- UI shell (T-211, §7.4) ----

    /// <summary>Smallest UI scale the player can choose.</summary>
    public double UiScaleMin { get; set; } = 0.75;

    /// <summary>Largest UI scale the player can choose.</summary>
    public double UiScaleMax { get; set; } = 1.5;

    /// <summary>The UI scale before the player chooses one.</summary>
    public double UiScaleDefault { get; set; } = 1;

    /// <summary>The distance between the UI scales the size button cycles through.</summary>
    public double UiScaleStep { get; set; } = 0.25;

    /// <summary>T-1082: the most skill bar slots the settings may ask for (three pages of the arc's six).</summary>
    public const int MaxHotbarSlots = 18;

    /// <summary>How many hotbar slots there are, on every page together (T-1082: 18, three pages of six, for a promoted character's 11 to 15 actives).</summary>
    public int HotbarSlots { get; set; } = 18;

    /// <summary>T-1082: how many slots the skill arc shows at once, one page; the bar's other slots are on the next pages.</summary>
    public int HotbarPageSlots { get; set; } = 6;

    /// <summary>The fewest rows the hotbar is laid out in (a narrow screen may need more).</summary>
    public int HotbarRows { get; set; } = 1;

    /// <summary>Side of a hotbar slot, in dp; never below the platform's smallest touch target.</summary>
    public double HotbarSlotDp { get; set; } = 56;

    /// <summary>Gap between hotbar slots, in dp.</summary>
    public double HotbarGapDp { get; set; } = 8;

    /// <summary>T-812: how many cells across the corner minimap shows around the player (a smaller map is shown whole).</summary>
    public int MinimapCornerCells { get; set; } = 24;

    /// <summary>T-812: the smallest side of the corner minimap, in dp after the UI scale; where the HUD has less room the map is the chat panel's Map button only.</summary>
    public double MinimapCornerMinDp { get; set; } = 72;

    /// <summary>
    /// Pretend the screen has a notch and a home indicator (debug builds only; the engine start-up ignores it in a release build), so the safe area can be
    /// tested on a desktop. The insets below are in dp.
    /// </summary>
    public bool DebugNotch { get; set; }

    /// <summary>Simulated left inset (the camera cut-out of a landscape phone), in dp.</summary>
    public double DebugNotchLeftDp { get; set; } = 48;

    /// <summary>Simulated top inset, in dp.</summary>
    public double DebugNotchTopDp { get; set; }

    /// <summary>Simulated right inset, in dp.</summary>
    public double DebugNotchRightDp { get; set; } = 24;

    /// <summary>Simulated bottom inset (the home indicator), in dp.</summary>
    public double DebugNotchBottomDp { get; set; } = 21;

    // ---- audio (ARCHITECTURE §7.8, §9) ----

    /// <summary>Simultaneous sound effect voices (§9: at most 24).</summary>
    public int AudioMaxVoices { get; set; } = 24;

    /// <summary>Minimum seconds between two plays of the same sound key, so 30 hits in one tick do not stack.</summary>
    public double AudioCooldownSeconds { get; set; } = 0.08;

    /// <summary>Sounds from further than this many world units from the camera focus are skipped (the camera sees about 15).</summary>
    public double AudioCullDistance { get; set; } = 30;

    /// <summary>Seconds a music or ambience change takes to crossfade.</summary>
    public double AudioCrossfadeSeconds { get; set; } = 2;

    /// <summary>Decoded effect sounds kept in memory, in megabytes (§9: 48).</summary>
    public double AudioEffectsBudgetMb { get; set; } = 48;

    /// <summary>Logs every sound played, skipped, stolen and crossfaded (the debug audio trace). Off by default.</summary>
    public bool AudioTrace { get; set; }

    /// <summary>Applies a <c>client_settings.json</c> document. Unknown keys are ignored; a malformed document throws <see cref="JsonException"/>.</summary>
    public void ApplyJson(ReadOnlySpan<byte> utf8)
    {
        var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw new JsonException("settings must be a JSON object");
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var key = reader.GetString() ?? string.Empty;
            reader.Read();
            if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
            {
                reader.Skip();
                continue;
            }
            var value = reader.TokenType == JsonTokenType.String
                ? reader.GetString() ?? string.Empty
                : reader.TokenType == JsonTokenType.Number ? reader.GetDouble().ToString("R", CultureInfo.InvariantCulture)
                : reader.TokenType == JsonTokenType.True ? "1" : reader.TokenType == JsonTokenType.False ? "0" : string.Empty;
            if (value.Length > 0 || reader.TokenType == JsonTokenType.String) Set(key, value);
        }
    }

    /// <summary>
    /// Applies command-line arguments of the form <c>--server url</c>, <c>--name n</c> or <c>--set key=value</c> (any settings key).
    /// Other arguments are left to their owners.
    /// </summary>
    public void ApplyArgs(string[] args)
    {
        for (var i = 0; i + 1 < args.Length; i++)
        {
            switch (args[i])
            {
                case "--server": ServerUrl = args[++i]; break;
                case "--name": DevName = args[++i]; break;
                case "--set":
                    var pair = args[++i];
                    var equals = pair.IndexOf('=');
                    if (equals > 0) Set(pair.Substring(0, equals), pair.Substring(equals + 1));
                    break;
            }
        }
    }

    private void Set(string key, string value)
    {
        switch (key)
        {
            case "server_url": ServerUrl = value; break;
            case "dev_name": DevName = value; break;
            case "store_url": StoreUrl = value; break;
            case "backoff_initial_seconds": BackoffInitialSeconds = Number(value); break;
            case "backoff_cap_seconds": BackoffCapSeconds = Number(value); break;
            case "backoff_jitter": BackoffJitter = Number(value); break;
            case "grace_seconds": GraceSeconds = Number(value); break;
            case "grace_margin_seconds": GraceMarginSeconds = Number(value); break;
            case "connect_timeout_seconds": ConnectTimeoutSeconds = Number(value); break;
            case "ping_interval_seconds": PingIntervalSeconds = Number(value); break;
            case "silence_timeout_seconds": SilenceTimeoutSeconds = Number(value); break;
            case "foreground_probe_seconds": ForegroundProbeSeconds = Number(value); break;
            case "shutdown_retry_seconds": ShutdownRetrySeconds = Number(value); break;
            case "world_list_refresh_seconds": WorldListRefreshSeconds = Math.Max(5, Number(value)); break;
            case "socket_poll_ms": SocketPollMs = (int)Number(value); break;
            case "fps_cap": FpsCap = (int)Number(value); break;
            case "render_delay_ticks": RenderDelayTicks = Number(value); break;
            case "turn_degrees_per_second": TurnDegreesPerSecond = Number(value); break;
            case "snap_distance_cells": SnapDistanceCells = Number(value); break;
            case "glide_cells_per_second": GlideCellsPerSecond = Number(value); break;
            case "corner_radius_cells": CornerRadiusCells = Math.Max(0, Math.Min(World.CornerTurn.MaxRadius, Number(value))); break;
            case "predict_own_movement": PredictOwnMovement = Number(value) != 0; break;
            case "prediction_confirm_seconds": PredictionConfirmSeconds = Math.Max(0.1, Number(value)); break;
            case "predict_max_path_cells": PredictMaxPathCells = Math.Max(1, (int)Number(value)); break;
            case "predicted_swing_seconds": PredictedSwingSeconds = Math.Max(0, Number(value)); break;
            case "theme": Theme = value; break;
            case "lod0_count": Lod0Count = (int)Number(value); break;
            case "full_rate_animated_count": FullRateAnimatedCount = (int)Number(value); break;
            case "reduced_animation_divisor": ReducedAnimationDivisor = Math.Max(1, (int)Number(value)); break;
            case "model_cache_limit": ModelCacheLimit = (int)Number(value); break;
            case "look_cache_limit": LookCacheLimit = Math.Max(1, (int)Number(value)); break;
            case "preview_turn_degrees": PreviewTurnDegreesPerSecond = Number(value); break;
            case "preview_drag_degrees": PreviewDragDegrees = Number(value); break;
            case "draw_appearance": DrawAppearance = Number(value) != 0; break;
            case "merge_by_image": MergeByImage = Number(value) != 0; break;
            case "gear_preload_limit": GearPreloadLimit = Math.Max(0, (int)Number(value)); break;
            case "piece_load_attempts": PieceLoadAttempts = Math.Max(1, (int)Number(value)); break;
            case "toon_shading": ToonShading = Number(value) != 0; break;
            case "outline_distance_cells": OutlineDistanceCells = Math.Max(0, Number(value)); break;
            case "outline_max_count": OutlineMaxCount = Math.Max(0, (int)Number(value)); break;
            case "pool_idle_limit": PoolIdleLimit = (int)Number(value); break;
            case "instantiate_per_frame": InstantiatePerFrame = Math.Max(1, (int)Number(value)); break;
            case "preload_models": PreloadModels = Number(value) != 0; break;
            case "threaded_load_without_renderer": ThreadedLoadWithoutRenderer = Number(value) != 0; break;
            case "camera_pitch_degrees": CameraPitchDegrees = Number(value); break;
            case "camera_fov_degrees": CameraFovDegrees = Number(value); break;
            case "camera_distance": CameraDistance = Number(value); break;
            case "camera_distance_min": CameraDistanceMin = Number(value); break;
            case "camera_distance_max": CameraDistanceMax = Number(value); break;
            case "camera_wheel_step": CameraWheelStep = Number(value); break;
            case "camera_zone_seconds": CameraZoneSeconds = Number(value); break;
            case "occluder_fade": OccluderFade = Number(value); break;
            case "tap_max_travel": TapMaxTravel = Number(value); break;
            case "touch_target_dp": TouchTargetDp = Number(value); break;
            case "tap_marker_seconds": TapMarkerSeconds = Number(value); break;
            case "flash_seconds": FlashSeconds = Number(value); break;
            case "impact_delay_seconds": ImpactDelaySeconds = Number(value); break;
            case "max_impact_delay_seconds": MaxImpactDelaySeconds = Number(value); break;
            case "stale_hit_seconds": StaleHitSeconds = Number(value); break;
            case "max_damage_numbers": MaxDamageNumbers = Math.Max(1, (int)Number(value)); break;
            case "damage_number_seconds": DamageNumberSeconds = Number(value); break;
            case "damage_number_lane_seconds": DamageNumberLaneSeconds = Number(value); break;
            case "max_effects": MaxEffects = Math.Max(1, (int)Number(value)); break;
            case "effect_seconds": EffectSeconds = Number(value); break;
            case "long_effect_seconds": LongEffectSeconds = Number(value); break;
            case "corpse_fade_seconds": CorpseFadeSeconds = Number(value); break;
            case "level_up_flash_seconds": LevelUpFlashSeconds = Number(value); break;
            case "long_press_seconds": LongPressSeconds = Number(value); break;
            case "pinch_dead_zone": PinchDeadZone = Number(value); break;
            case "info_panel_seconds": InfoPanelSeconds = Number(value); break;
            case "joystick_enabled": JoystickEnabled = Number(value) != 0; break;
            case "joystick_swap_sides": JoystickSwapSides = Number(value) != 0; break;
            case "joystick_radius_dp": JoystickRadiusDp = Math.Max(32, Math.Min(96, Number(value))); break;
            case "joystick_dead_zone": JoystickDeadZone = Math.Max(0, Math.Min(0.9, Number(value))); break;
            case "joystick_hysteresis_degrees": JoystickHysteresisDegrees = Math.Max(0, Math.Min(22.5, Number(value))); break;
            case "steer_look_ahead_cells": SteerLookAheadCells = Math.Max(1, Math.Min(8, (int)Number(value))); break;
            case "steer_retarget_cells": SteerRetargetCells = Math.Max(0, Math.Min(4, (int)Number(value))); break;
            case "steer_min_interval_seconds": SteerMinIntervalSeconds = Math.Max(0.1, Number(value)); break;
            case "hold_move_seconds": HoldMoveSeconds = Math.Max(0, Number(value)); break;
            case "hold_dead_zone_cells": HoldDeadZoneCells = Math.Max(0, Number(value)); break;
            case "ui_scale_min": UiScaleMin = Number(value); break;
            case "ui_scale_max": UiScaleMax = Number(value); break;
            case "ui_scale_default": UiScaleDefault = Number(value); break;
            case "ui_scale_step": UiScaleStep = Number(value); break;
            case "hotbar_slots": HotbarSlots = Math.Max(0, Math.Min(MaxHotbarSlots, (int)Number(value))); break;
            case "hotbar_page_slots": HotbarPageSlots = Math.Max(1, Math.Min(Ui.SkillArcLayout.MaxSlots, (int)Number(value))); break;
            case "hotbar_rows": HotbarRows = Math.Max(1, Math.Min(4, (int)Number(value))); break;
            case "hotbar_slot_dp": HotbarSlotDp = Number(value); break;
            case "hotbar_gap_dp": HotbarGapDp = Number(value); break;
            case "minimap_corner_cells": MinimapCornerCells = Math.Max(4, Math.Min(256, (int)Number(value))); break;
            case "minimap_corner_min_dp": MinimapCornerMinDp = Math.Max(48, Number(value)); break;
            case "audio_max_voices": AudioMaxVoices = Math.Max(1, Math.Min(64, (int)Number(value))); break;
            case "audio_cooldown_seconds": AudioCooldownSeconds = Math.Max(0, Number(value)); break;
            case "audio_cull_distance": AudioCullDistance = Math.Max(1, Number(value)); break;
            case "audio_crossfade_seconds": AudioCrossfadeSeconds = Math.Max(0, Number(value)); break;
            case "audio_effects_budget_mb": AudioEffectsBudgetMb = Math.Max(1, Number(value)); break;
            case "audio_trace": AudioTrace = Number(value) != 0; break;
            case "debug_notch": DebugNotch = Number(value) != 0; break;
            case "debug_notch_left_dp": DebugNotchLeftDp = Number(value); break;
            case "debug_notch_top_dp": DebugNotchTopDp = Number(value); break;
            case "debug_notch_right_dp": DebugNotchRightDp = Number(value); break;
            case "debug_notch_bottom_dp": DebugNotchBottomDp = Number(value); break;
        }
    }

    private static double Number(string value) => double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
}
