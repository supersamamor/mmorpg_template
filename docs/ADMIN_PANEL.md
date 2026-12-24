# Staff panel (`Game.Admin`, T-805)

The web panel staff use: server status, accounts and characters, a character's saved state, the audit log, pages for moderation, support, the server and chat reports (T-809)
and the commands their role allows. It is a separate ASP.NET Core
Blazor Server app (`src/Game.Admin`) that does everything through the server's admin API ([ADMIN_API.md](ADMIN_API.md)). It references `Game.Shared` and `Game.Content`
only, never `Game.Server`; it has no database connection and no game rule.

```
Staff browser ──HTTPS, sign-in at your provider──► Game.Admin ──service credential, private network──► Game.Server admin API
```

## 1. Try it on one PC

You need a local game server with its admin API on, which needs a database ([MOBILE_BUILD.md](MOBILE_BUILD.md) §8.1: `docker compose up -d postgres`,
`GAME_DB_CONNECTION`, then `--migrate` once). No identity provider is needed: use the **development sign-in**.

Make one credential and give it to both. In the first terminal (the server):

```powershell
$env:GAME_ADMIN_CREDENTIAL = [Convert]::ToBase64String((1..32 | ForEach-Object { Get-Random -Maximum 256 }))   # for this PC only; anywhere else use a real random secret
```

```powershell
dotnet run --project src/Game.Server -- --admin-port 7781
```

In the second (the panel), with the **same** value in `GAME_ADMIN_CREDENTIAL`:

```powershell
$env:DOTNET_ENVIRONMENT = "Development"; $env:AdminPanel__DevelopmentSignIn = "true"
```

```powershell
dotnet run --project src/Game.Admin
```

Open <http://127.0.0.1:7790>, choose a name and a role, and sign in. The defaults are the local ones: the panel on `http://127.0.0.1:7790`, the server at
`http://127.0.0.1:7781`, names read from the `content/` folder above the working directory. Without `DOTNET_ENVIRONMENT=Development` the panel is in Production and
refuses these settings. To run it for real, publish it (`dotnet publish`, or the image in §7); `dotnet run` in Production serves no style sheet or script.

### The development sign-in, and how it is refused

It has no password: whoever can open the page picks any role. It is for local use only, and four things keep it there:

1. It is **off** unless `AdminPanel:DevelopmentSignIn` is `true`.
2. With it on in any environment other than `Development`, **the panel does not start** (`PanelSettings.Problems`).
3. Its address (`POST /signin/development`) is **mapped only** in Development with the setting on; otherwise it is a 404 and the sign-in page does not show it.
4. In Development the panel listens on **loopback only** (another address stops the start), and the address answers only a caller from loopback.

It also needs the page's antiforgery token, and requests naming any host but `localhost`, `127.0.0.1` or `[::1]` are refused, so a web page elsewhere cannot use it through your
browser. Its staff ids are `development|<name>`, so audit rows made with it are easy to tell apart. **Never set `DOTNET_ENVIRONMENT=Development` on a deployed panel.** A reverse proxy
or port forward in front of a development panel would make every caller look local: do not put one there.

### 1.1 With local play: two worlds and a scoped GM

The local game ([LOCAL_PLAY.md](LOCAL_PLAY.md) §2.1) started with two or more worlds has each world's admin API on, published on this PC's loopback only. With **one** world the play
stack's admin API is off, so use `-Worlds 2` (or more) to try the panel with it.

```powershell
powershell -ExecutionPolicy Bypass -File .\play-local.ps1 -Worlds 2
```

Then, in a second terminal:

```powershell
powershell -ExecutionPolicy Bypass -File .\.play\mmo-play\start-panel.ps1
```

Open <http://127.0.0.1:7790>; Ctrl+C in that terminal stops the panel. The play script writes `start-panel.ps1` at every start with two or more worlds. It sets these for the panel only and
runs `dotnet run --project src/Game.Admin`. This is the development configuration for two worlds with the default ports (with more worlds, one `Worlds__<id>__...` pair each):

```
DOTNET_ENVIRONMENT=Development
AdminPanel__DevelopmentSignIn=true
Worlds__main__Url=https://127.0.0.1:7800
Worlds__reedmoor__Url=https://127.0.0.1:7801
Worlds__reedmoor__Name=Reedmoor
Server__CertificatePath=<repository>\.play\mmo-play\certs\server.pem     (the play certificate is self-signed: the panel accepts exactly it)
GAME_ADMIN_CREDENTIAL=<read from .play\mmo-play\admin-credential.txt>
```

The picker calls the first world `main`; its Status page shows the name players see. To listen elsewhere, set `$env:AdminPanel__Listen` before you run the script.

**Sample staff.** The development sign-in keeps no list of staff: you type who you are on its page. Use these two:

| Who | Display name | Role | Worlds |
|-----|--------------|------|--------|
| Admin of every world | `Ada` | `admin` | leave empty |
| GM of the second world only | `Bram` | `gm` | `reedmoor` |

Register in the game and make a character on each world first, so there is something to look at.

- **As Ada:** the header's picker offers `main` and `Reedmoor (reedmoor)`; **Switch** changes which world the pages ask. Status lists both worlds. Characters shows both worlds' characters.
- **Sign out, then as Bram:** there is nothing to pick, only Reedmoor. Status lists Reedmoor only, and Characters only Reedmoor's. On the Commands page the account-wide commands (ban, mute,
  the support requests, chat reports) say they need every world, and the live world settings say they need `admin`. Chat reports and the deletion and export queue are refused
  (`out_of_scope`). Send an announcement (Commands, announce): the audit log shows it as Bram's, on `reedmoor`. The address of a `main` character's page (copy it while you are Ada) answers
  that there is no such character.

With your own identity provider the same two people are two groups (§3.1; the group names are your own):

```
Oidc__Roles__admin=game-admins
Oidc__WorldRoles__0__Group=gm-reedmoor
Oidc__WorldRoles__0__Role=gm
Oidc__WorldRoles__0__Worlds=reedmoor
```

## 2. Settings

From `appsettings.json` beside the app, environment variables (`:` is written `__`, e.g. `AdminPanel__Listen`) or the command line (`--AdminPanel:Listen=...`). The panel checks
them all at start and lists every problem. **Secrets are never settings**: each is an environment variable, and a setting can only change the variable's name. A list is one
text separated by `;`, or numbered entries (`Oidc__Roles__gm__0`).

| Setting | Default | Meaning |
|---------|---------|---------|
| `AdminPanel:Listen` | `http://127.0.0.1:7790` | `http(s)://address:port` (an IP address or `localhost`). HTTPS everywhere but Development on loopback. `Kestrel:Endpoints` is refused |
| `AdminPanel:CertificatePath` | none | The `.pfx` for HTTPS; its password is the variable `AdminPanel:CertificatePasswordEnv` names (`GAME_PANEL_CERTIFICATE_PASSWORD`) |
| `AdminPanel:PrivateNetwork` | `false` | **Required** to listen on anything but loopback: your word that only staff can reach it (§5) |
| `AdminPanel:AllowedHosts` | the loopback names | The host names requests may use; required off loopback; no wildcards |
| `AdminPanel:DevelopmentSignIn` | `false` | §1; Development only |
| `AdminPanel:SessionMinutes` | 480 | How long a sign-in lasts (5-1440). Never extended |
| `AdminPanel:StatusRefreshSeconds` | 10 | The status page's timer (at least 5) |
| `AdminPanel:ContentDirectory` | found above the working directory | `content/`, read once at start for names. Without it pages show ids |
| `AdminPanel:KeyDirectory` | ASP.NET Core's | Where cookie and antiforgery keys are kept (a volume in a container, or every restart signs everyone out) |
| `Server:Url` | `http://127.0.0.1:7781` | The admin API. `https://` (http only to loopback in Development). The one world when `Worlds` names none |
| `Server:World` | `main` | That one world's id (its server's `--world-id`) |
| `Worlds:<id>:Url`, `Worlds:<id>:Name` | none | T-821: each world's admin API (§2.1), in the order the picker shows them. With it, `Server:Url` is not used |
| `Server:CredentialEnv` | `GAME_ADMIN_CREDENTIAL` | The variable with the service credential: the server's own, 32+ printable characters |
| `Server:TimeoutMs` | 12000 | Above the server's request bound (10 s), so the server's own `timeout` arrives first |
| `Server:CertificatePath` | none | A PEM certificate accepted besides the system's authorities: exactly that certificate, for the right host, within its dates. For a self-signed or private one |
| `Oidc:Authority`, `Oidc:ClientId` | none | Your provider and the panel's client there |
| `Oidc:ClientSecretEnv` | `GAME_PANEL_OIDC_CLIENT_SECRET` | The variable with the client secret |
| `Oidc:Scopes` | `openid;profile` | `openid` is always asked for |
| `Oidc:RoleClaim` | `groups` | The claim that names the staff member's groups or app roles |
| `Oidc:NameClaim` | `name` | The display name |
| `Oidc:UseUserInfo` | `false` | Also ask the userinfo endpoint, for providers that put groups only there |
| `Oidc:Roles:support`, `:gm`, `:admin` | none | The claim values that give each role **on every world** |
| `Oidc:WorldRoles:<n>:Group`, `:Role`, `:Worlds` | none | T-821: a claim value that gives a role on **some worlds** only (§3.1). `Worlds` is a list of the panel's world ids |

### 2.1 Several worlds (T-821)

Each world (ADR-004: one `Game.Server` with its own `--world-id`) has its own admin listener. Name each in `Worlds`; the key is the world id, which must be that server's `--world-id`:

```
Worlds__east__Url=https://10.8.0.1:7781
Worlds__east__Name=Eastmarch
Worlds__west__Url=https://10.8.0.2:7781
Worlds__west__Name=Westfold
```

Up to 32 worlds, each with an address of its own. The service credential (`Server:CredentialEnv`), `Server:TimeoutMs` and `Server:CertificatePath` hold for every world: start each world's
server with the same credential. Without `Worlds` the panel has one world, `Server:World` at `Server:Url`, as before T-821.

## 3. Set up your identity provider

Any OpenID Connect provider with the authorization-code flow works (Microsoft Entra ID, Okta, Auth0, Keycloak, Google Workspace and others). The template was **tested against
an in-process test provider only**, not against a real one.

1. Make a **confidential web client** (it has a secret). Flow: authorization code; the panel uses PKCE too. Scopes `openid profile`.
2. Redirect URI: `https://<your panel host>/signin-oidc`.
3. **Require MFA for this client at the provider** (a policy on the application or on the staff groups). **The panel does not check for a second factor**: MFA is the provider's
   job, and without that policy a password alone signs staff in.
4. Make one group (or app role) per staff role and put them in the ID token under a claim; set `Oidc:RoleClaim` to it. Assign only staff to the client.
5. Configure the panel:

```
Oidc__Authority=https://login.example.com/realms/staff
Oidc__ClientId=game-staff-panel
GAME_PANEL_OIDC_CLIENT_SECRET=(from your secret store)
Oidc__RoleClaim=groups
Oidc__Roles__support=game-support
Oidc__Roles__gm=game-masters;game-leads
Oidc__Roles__admin=game-admins
```

### 3.1 Roles per world (T-821)

A group in `Oidc:Roles` gives its role on **every world**. A group in `Oidc:WorldRoles` gives its role on the worlds it names only:

```
Oidc__WorldRoles__0__Group=gm-east
Oidc__WorldRoles__0__Role=gm
Oidc__WorldRoles__0__Worlds=east
Oidc__WorldRoles__1__Group=gm-west-and-north
Oidc__WorldRoles__1__Role=gm
Oidc__WorldRoles__1__Worlds=west;north
```

At sign-in a person gets **one role and one scope**: the highest role any of their groups gives; on every world if an every-world group gives that role, else on every world the world groups
that give it name. A lower role the person also holds is not kept (an `admin` of `east` who is also a `gm` everywhere signs in as `admin` on `east` only): give such a person one group that says
what they should have. The scope goes to the server with every request (`X-Staff-Worlds`) and the server checks it ([ADMIN_API.md](ADMIN_API.md) "Worlds and scopes"). A role on some worlds
never reaches the account-wide commands (bans, mutes, the deletion and export queue, chat reports), which follow the person into every world. A world named in `WorldRoles` must be one of
the panel's `Worlds`, or the panel does not start.

Group values are compared exactly, letter case too (some providers send group **ids**, not names: use what is in the token). Somebody in several groups gets the highest role;
somebody in none is not signed in. The staff id the server records is the token's `sub`; it must be 1-128 of `A-Z a-z 0-9 . _ - @ : |`, or the sign-in is refused. The panel
keeps in its cookie only that id, the display name, the role, its worlds (T-821) and when the sign-in ends: no token, e-mail or group list.

**What takes effect when.** A role taken away or an account disabled at the provider counts at the next sign-in: at most `SessionMinutes` later. Restarting the panel does not
end sign-ins whose keys it keeps. To cut everyone off at once, change the service credential or delete the key directory. **Sign out** ends the panel's sign-in (a copy of its
cookie too, until the panel restarts), not the one at the provider: pressing "Sign in" may sign the same person in again without a password, so on a shared PC sign out
there too.

## 4. Roles and pages

**The world picker** (T-821) in the header lists the panel's worlds that the staff member's scope reaches, and every page calls the picked world's admin API. With one world it only names it.
The pick is kept for the sign-in in the panel's memory (a restart starts at the first world again). A command is sent to the world its confirmation named, even if another tab picks another
world meanwhile; the form and the confirmation say which world, and an account-wide command says that it is account-wide. A character or audit row shows its world, and the audit log's search
has a world filter.

| Role | May |
|------|-----|
| `support` | Every page; kick, mute and unmute, the support requests, close a chat report |
| `gm` | What `support` may, and ban and unban, item, currency and unstick fixes, announce, close a stall and move a character to another channel (T-1050) |
| `admin` | Everything, maintenance too |

Which command needs which role is the **server's** table (`GET /admin/v1/commands`), and the **server checks every command anyway**: its refusal is shown in words. A button
on a page about a target (an account, a character, the server, a chat report) is **shown only** to a role that may run it. The command lists (the Commands page, and each
target's "Commands" row with Kick and anything the panel has no page for) grey out what is above the signed-in role, and a lowest role the panel does not know.

| Page | Shows | Actions beside it (lowest role as the server ships) |
|------|-------|----------------------------------------------------|
| Status | The picked world (players and limit, logins, new characters), then players, connections, content hash, error counts, each map instance's tick times, saving, and a row per world of the scope (status term, players, limit, logins, new characters) from the shared list. Asks again every `StatusRefreshSeconds` over the page's live connection. Warns when the panel's content differs from the server's | |
| Accounts | Search by name prefix or id, a page at a time | |
| An account | The account, whether it is banned or muted now, its bans, mutes and support requests, its characters | Kick (`support`); Ban or Unban (`gm`), whichever fits; Mute or Unmute (`support`); open a deletion or export request, and Complete or Cancel an open one (`support`) |
| Characters | Search by name prefix or id | |
| A character | Its saved state (items, skills, quests, outfits, what was set aside) with names from content, and the item, currency and place changes staff made to it, a page at a time; (T-1050) where it is in the picked world now: map, channel, whether its stall is open and whether anybody plays it, with a link to its stall | Give item, give or take currency, unstick (`gm`); Remove beside each saved item entry (`gm`); Move to another channel when it is on a channeled map, Close its stall when one is open (`gm`) |
| Stalls (T-1050) | The vending stalls open in the picked world now, oldest first, a page at a time: number, owner (linked to the character), map, channel, sign, listings, whether the owner plays or is away. From the world's memory, never the database | |
| A stall (T-1050) | Its listings (item, units for sale, price of one, refine, cards, entry), what it holds for its owner, its owner and place | Close this stall (`gm`) |
| Server | The picked world: players online, player limit, logins, new characters, maintenance (on or off, since when, when games end), and (T-1050) each open channel of each channeled map: players against the map's limit (full ones marked), the most channels, tick times | Announce (`gm`); start or end maintenance, change the player limit, close or open logins and new characters (`admin`), whichever fits |
| Chat reports | Open reports first, then closed, six of each a page: the reported line, channel, when said and when reported, sender and reporter by name, linked to their character and account | Close (`support`, open ones), Mute sender (`support`), Ban sender (`gm`) |
| Audit log | Search by target, staff, action and time (UTC); older pages | |
| Commands | What the server offers, each command's lowest role and whether it is account-wide | Every command (an account-wide one greyed out for a role on some worlds) |

If the account's bans and mutes, or the server's status, cannot be read, the page says why and offers both sides (Ban and Unban, say): the server refuses what does not fit.

**One road for every change.** A button opens that command's page: its own fields (an item is picked from the panel's content; an entry to remove from the character's saved
state; an announcement counts its characters as you type, up to 80), a required reason, then a confirmation that says who and what it is about and shows the exact JSON. A link
fills in only ids, the entry, request or report number and the request's kind: never a reason, a text or an amount.

**A command is sent once.** The panel retries nothing that writes. The confirmation works once, for five minutes: a reload or a double press sends nothing. If no answer comes back
(timeout, broken connection), the page says the command **may** have been applied and gives the request id to look for in the audit log. An item or currency fix to a character
that is playing may answer `accepted` with `saving: pending` and no audit row yet: the row is written with the character's next save.

**The data export** (Complete on an export request). The server's answer holds everything stored about the account; the result page offers it as a JSON file to download,
never shows it as text, and the panel **keeps no copy** (no file, no memory, no log; the page is `no-store`). Save it on that page: leaving or reloading it loses the download,
and the request is closed, so to get it again open a new export request. There is no separate download request: the audit row is the server's own for `complete_request`, which
says who made the export and when, not whether the file was saved. The panel reads answers up to 8 MiB; a larger export arrives as "the panel does not know whether..." and
cannot be downloaded here (call the admin API directly, [ADMIN_API.md](ADMIN_API.md)). The download is a `data:` address in that one page; the file on the staff member's
computer is personal data: send it only to the account's owner, then delete it.

**Chat reports** show a line a player reported. **It is personal data**: never copy it, or part of it, into a reason or an announcement; the page and the forms opened from it
say so. The panel never puts it into a field, an address or a log. Names are read from the server each time the page is opened and kept nowhere. Each name is a request
against the credential's rate limit (§6), which all staff share; when a name cannot be read the page shows ids.

**Commands without a page.** Every command the server has today has a page. One added to the server later gets a general form: up to eight named fields, each text, whole number
or true/false, and the reason. It is safe in that it decides nothing: the confirmation shows the exact JSON, and the server checks the role, each field and the reason, and audits
it. It cannot send lists or nested objects, and it explains nothing about the fields, so give a command staff use often a page of its own: its fields in `CommandForms.Known`, a
button (`ActionLink`) beside what it is about, and a test. The form's checks are only what a field needs to be sent as typed and the limits `Game.Shared` states.

**Stalls and channels** (T-1050). A stall has no player-written text: its sign is one of the game's fixed terms, so the pages show nothing a player typed. Closing a stall deletes
nothing: the listed items never left the owner's bag, and what the stall holds goes to the owner (at once, or at its next sign-in when it is away; a stall whose owner is away leaves the
world with it). Moving a character goes by the rules of a player's own switch, the cooldown included: the confirmation says where the character is now, and a refusal (a fight, a trade,
an open stall, the cooldown, a full or closed channel) is shown in words. Sales are not traced here (no record of past sales is kept: a later task), and a whole channel cannot be closed.

**Reasons hold no personal data.** The warning beside every reason box says to describe what happened and never to write a name, an e-mail address or anything else about a person,
or what someone said in chat: reasons are kept in the audit log, which nothing can change, also after an account is erased ([STORE_COMPLIANCE.md](STORE_COMPLIANCE.md) §6).
The same goes for an announcement's text, which is in its audit row. The panel cannot check this: tell staff in your own rules too.

## 5. Security notes for a fork

**Keep it off the public internet (ARCHITECTURE §12.2).** By default the panel listens on loopback only. To let staff reach it, choose one:
- **VPN (preferred):** listen on the VPN interface's address, so only people on the VPN can connect.
- **Allowlist:** a firewall or security group in front that lets only your office or VPN addresses reach the port.

Either way set `AdminPanel:PrivateNetwork=true` and `AdminPanel:AllowedHosts`. **The panel cannot check your network**: that setting is your statement, and it has no IP
allowlist of its own. The sign-in is a second wall, not a reason to expose the panel. The server's admin port is a separate matter and is reachable only from the panel
([ADMIN_API.md](ADMIN_API.md)).

**What the panel does**
- HTTPS only outside Development, with HSTS. Cookies are `__Host-`, `Secure`, `HttpOnly` (session `SameSite=Lax` for the provider's way back, antiforgery `Strict`).
  Antiforgery tokens on every post.
- A content security policy of `default-src 'none'` with this origin only: no inline script or style, no third-party script, style or font, no framing. The scripts are Blazor's and
  `wwwroot/panel.js`, which only counts typed characters. Pages are `no-store`,
  `Referrer-Policy: no-referrer`.
- Every address needs a sign-in except the sign-in, its callback, the error page, the not-found answer and the static files. Requests naming a host not in the list get a 400.
- The staff id and role come from the sign-in cookie alone. Nothing the browser sends (field, header, query) can set them.
- The service credential and the client secret come from the environment, go to the server and the provider only, and are never on a page or in a log. The HTTP client's own
  logging is removed (it can print headers), and it follows no redirect and uses no proxy or cookies.
- Panel log lines name staff by id and role, with the command, its outcome and the request id: no reason, no player name.

**What is yours to do**
- Whoever has the **service credential** can name any staff member and role to the server ([ADMIN_API.md](ADMIN_API.md) "Trust"), and whoever controls the panel's host has it.
  Keep it in a secret store, rotate it, and look after that host as you would the database's.
- MFA and who is in the staff groups (§3).
- **Player data:** pages show usernames, character names and saved state to every role. Search words travel in the page's address (`?name=`); the panel does not log
  addresses at its default log levels, but a proxy in front may, and the browser keeps them in its history. Raising `Logging:LogLevel:Microsoft.AspNetCore` to `Information`
  writes them to the panel's log.
- **One instance.** Pending confirmations and signed-out sign-ins are kept in the process, and the status page holds a live connection. Behind a load balancer use one instance,
  or build shared storage for both and sticky connections.
- A proxy that terminates TLS in front is not set up here (no forwarded headers): give the panel its own certificate, or add and test that yourself.
- Keep the packages up to date.

## 6. When something fails

| You see | Do |
|---------|----|
| The panel exits listing its settings' problems | Each line names the setting |
| "The game server could not be reached" | Is the server up with `--admin-port`? Is `Server:Url` the admin port, not the game's? |
| "refused the panel's service credential" | The two `GAME_ADMIN_CREDENTIAL` values differ. After five wrong ones the server makes that address wait |
| "certificate is not trusted" | A private or self-signed certificate: `Server:CertificatePath`; the URL's host must be in the certificate |
| "Too many requests" | All staff share the credential's rate limit (10 a second, bursts of 30: `--admin-rate-limit-*` on the server) |
| Ids without names, or the content warning on Status | Give the panel the server's `content/` (`AdminPanel:ContentDirectory`) and restart it |
| A blank Status page that does not refresh | The WebSocket to the panel is blocked, or the request's host is not allowed |

## 7. Container

```powershell
docker build -f src/Game.Admin/Dockerfile -t game-admin-panel .
```

The image holds the published panel and `content/`, runs as an unprivileged user in Production and listens where `AdminPanel__Listen` says: for example
`https://0.0.0.0:8443` with `AdminPanel__PrivateNetwork=true`, `AdminPanel__AllowedHosts`, a mounted certificate, `Server__Url`, the `Oidc__*` settings, a volume for
`AdminPanel__KeyDirectory` (writable by the container's user) and the secrets from your orchestrator. Publish the port on the VPN or private interface only. Rebuild it when
`content/` changes, so names stay right.

**It is not in `docker-compose.yml`, on purpose.** The compose file's services are for development and local play. A panel in a container
is Production, where the panel needs an identity provider that a local stack does not have (the development sign-in is refused there). A service that cannot start without a
fork's own provider would only mislead; try the panel with `dotnet run` (§1, §1.1).
