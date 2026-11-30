using System;
using System.Buffers;
using System.Collections.Generic;
using System.Text.Json;
using Game.Shared.Protocol;
using Game.Shared.Vocabulary;

namespace Game.Client.Core.Accounts;

/// <summary>Which account endpoint a request is for.</summary>
public enum AccountCall
{
    /// <summary>Create an account and sign in.</summary>
    Register,

    /// <summary>Sign in.</summary>
    SignIn,

    /// <summary>Sign out.</summary>
    SignOut,

    /// <summary>List the characters.</summary>
    List,

    /// <summary>Create a character.</summary>
    Create,

    /// <summary>Delete a character.</summary>
    Delete,

    /// <summary>Change the password (T-710).</summary>
    ChangePassword,

    /// <summary>Delete the account (T-703).</summary>
    DeleteAccount,

    /// <summary>Take the deletion back and sign in (T-703).</summary>
    Keep,

    /// <summary>List the worlds for the server select (T-820).</summary>
    Worlds,
}

/// <summary>One request to the account endpoints. It may hold a password or a token: never log one, and drop it once sent.</summary>
public sealed class AccountHttpRequest
{
    /// <summary>Creates a request.</summary>
    public AccountHttpRequest(AccountCall call, string method, string url, byte[]? body, string? token)
    {
        Call = call;
        Method = method;
        Url = url;
        Body = body;
        Token = token;
    }

    /// <summary>What it is for.</summary>
    public AccountCall Call { get; }

    /// <summary><c>GET</c>, <c>POST</c> or <c>DELETE</c>.</summary>
    public string Method { get; }

    /// <summary>The full URL.</summary>
    public string Url { get; }

    /// <summary>The JSON body, or null.</summary>
    public byte[]? Body { get; }

    /// <summary>The session token for the <c>Authorization</c> header, or null.</summary>
    public string? Token { get; }
}

/// <summary>The answer to a request.</summary>
public readonly struct AccountHttpResponse
{
    /// <summary>Creates an answer.</summary>
    public AccountHttpResponse(int status, byte[] body)
    {
        Status = status;
        Body = body;
    }

    /// <summary>The HTTP status, or 0 when the server could not be reached (or its answer could not be used).</summary>
    public int Status { get; }

    /// <summary>The body.</summary>
    public byte[] Body { get; }
}

/// <summary>The HTTP seam: one request at a time, called and polled on the main thread. It follows no redirect (a token must not travel to another address).</summary>
public interface IAccountTransport
{
    /// <summary>Sends a request; its answer comes out of <see cref="TryDequeue"/>.</summary>
    void Send(AccountHttpRequest request);

    /// <summary>The answer, once there is one.</summary>
    bool TryDequeue(out AccountHttpResponse response);
}

/// <summary>The client's half of the account endpoints' JSON (the server's half is <c>AccountEndpoints</c>). By hand, like <c>ProtocolJson</c>: no reflection.</summary>
public static class AccountJson
{
    /// <summary>The body of a registration or a sign-in.</summary>
    public static byte[] Write(CredentialsRequest request) => Object(w =>
    {
        w.WriteString("username", request.Username);
        w.WriteString("password", request.Password);
    });

    /// <summary>The body of a password change (T-710).</summary>
    public static byte[] Write(ChangePasswordRequest request) => Object(w =>
    {
        w.WriteString("current", request.Current);
        w.WriteString("new", request.New);
    });

    /// <summary>The body of an account deletion (T-703).</summary>
    public static byte[] Write(DeleteAccountRequest request) => Object(w => w.WriteString("password", request.Password));

    /// <summary>Reads how many seconds are left until a deleted account is erased, or null.</summary>
    public static long? ReadErasedIn(byte[] utf8) => Read(utf8, root => new AccountErrorAnswer(string.Empty, root.GetProperty("erased_in").GetInt64()))?.RetryAfterSeconds;

    /// <summary>The body of a character creation.</summary>
    public static byte[] Write(CreateCharacterRequest request) => Object(w =>
    {
        w.WriteString("name", request.Name);
        if (request.World is { Length: > 0 } world) w.WriteString("world", world);   // T-820: left out, the world answering
        if (request.Appearance is not { } choice) return;
        w.WriteStartObject("appearance");
        if (choice.Gender is not null) w.WriteString("gender", choice.Gender);
        if (choice.Skin is not null) w.WriteString("skin", choice.Skin);
        if (choice.Face is not null) w.WriteString("face", choice.Face);
        if (choice.Hair is not null) w.WriteString("hair", choice.Hair);
        if (choice.HairColor is not null) w.WriteString("hair_color", choice.HairColor);
        w.WriteEndObject();
    });

    /// <summary>Reads a new session, or null.</summary>
    public static SessionAnswer? ReadSession(byte[] utf8) => Read(utf8, root =>
        root.GetProperty("token").GetString() is { Length: > 0 } token ? new SessionAnswer(token, root.GetProperty("expires_in").GetInt64()) : null);

    /// <summary>Reads the character list, or null.</summary>
    public static CharactersAnswer? ReadCharacters(byte[] utf8) => Read(utf8, root =>
    {
        var list = new List<CharacterRecord>();
        foreach (var item in root.GetProperty("characters").EnumerateArray()) list.Add(Character(item));
        return new CharactersAnswer(root.GetProperty("slots").GetInt32(), root.GetProperty("name_min").GetInt32(), root.GetProperty("name_max").GetInt32(), list);
    });

    /// <summary>
    /// Reads the world list (T-820), or null. A world whose id is not a world id is left out (it would go into a URL); a name longer than a world name may be is cut to
    /// <see cref="WorldIds.MaxNameLength"/>, so a wrong row cannot break the screen's layout. A missing <c>address</c> is null: the address signed in on.
    /// </summary>
    public static WorldsAnswer? ReadWorlds(byte[] utf8) => Read(utf8, root =>
    {
        var list = new List<WorldRecord>();
        foreach (var item in root.GetProperty("worlds").EnumerateArray())
        {
            var id = Text(item, "id");
            if (!WorldIds.IsValid(id)) continue;
            var name = Text(item, "name");
            if (name.Length > WorldIds.MaxNameLength) name = name.Substring(0, WorldIds.MaxNameLength);
            var address = item.TryGetProperty("address", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
            list.Add(new WorldRecord(id, name.Length > 0 ? name : id, address, Text(item, "status"), item.GetProperty("new_characters").GetBoolean(), Math.Max(0, item.GetProperty("characters").GetInt32())));
        }
        var current = root.TryGetProperty("current", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() ?? string.Empty : string.Empty;
        return new WorldsAnswer(current, list);
    });

    /// <summary>Reads a refusal, or null.</summary>
    public static AccountErrorAnswer? ReadError(byte[] utf8) => Read(utf8, root =>
        root.GetProperty("error").GetString() is { Length: > 0 } error ? new AccountErrorAnswer(error, root.TryGetProperty("retry_after", out var retry) || root.TryGetProperty("erased_in", out retry) ? retry.GetInt64() : 0) : null);

    private static CharacterRecord Character(JsonElement item) =>
        new CharacterRecord(Text(item, "id"), item.GetProperty("slot").GetInt32(), Text(item, "name"), Text(item, "job"), Looks(item));

    /// <summary>The character's looks (T-705), or null when the answer has none or a part is missing; an id is taken as it is, the bundle is not asked.</summary>
    private static AppearanceRecord? Looks(JsonElement item)
    {
        if (!item.TryGetProperty("appearance", out var a) || a.ValueKind != JsonValueKind.Object) return null;
        string? Part(string name) => a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var (gender, skin, face, hair, color) = (Part("gender"), Part("skin"), Part("face"), Part("hair"), Part("hair_color"));
        return gender is null || skin is null || face is null || hair is null || color is null ? null : new AppearanceRecord(gender, skin, face, hair, color);
    }

    private static string Text(JsonElement item, string field) => item.GetProperty(field).GetString() ?? throw new FormatException(field);

    private static T? Read<T>(byte[] utf8, Func<JsonElement, T?> read) where T : class
    {
        try
        {
            using var document = JsonDocument.Parse(utf8);
            return document.RootElement.ValueKind == JsonValueKind.Object ? read(document.RootElement) : null;
        }
        catch (Exception e) when (e is JsonException || e is KeyNotFoundException || e is InvalidOperationException || e is FormatException)
        {
            return null; // not the answer of an account endpoint
        }
    }

    private static byte[] Object(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            write(w);
            w.WriteEndObject();
        }
        return buffer.WrittenSpan.ToArray();
    }
}
