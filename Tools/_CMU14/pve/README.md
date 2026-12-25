# CM14 PvE operations

Open **PvE operation** in the lobby or the admin menu’s **Round** tab. The command is `cmu-operation`.
An active admin with Admin, Round and Spawn can select a connected account in **GM tools** and choose **Appoint GM**.
The star marks an appointed GM. **Revoke GM** removes the appointment. A round reset, permission reload,
disconnect or deadmin also ends the grant. A GM cannot appoint other GMs. Existing staff keep their own
permissions. The temporary grant covers Admin, Round, Spawn and the appointing admin’s available Fun,
Mapping, AdminGhost, GhostSenses, FreeZoom and PlayerList flags. Only appoint trusted operators.

## Join an operation

Open **Customize → PvE**. Set one role to **High** and use **Medium** and **Low** for backups.
Choosing a new High moves the previous High to Medium. **Never** removes an application.
Click **Why locked?** for the requirements. Use the loadout and rank buttons
where available. **GM kit** and **GM rank** mean the GM supplies that part of the role.
The clothing preview uses regular equipment. Save your character edits, return to the lobby and ready up.
**Operation briefing and roles** in the lobby uses the same priorities.

The PvE server sets `cmu.game.pve_lobby = true`. Each new lobby starts with a squad leader, corpsman,
automatic rifleman and five riflemen. No GM action is needed to pick a role. A published roster
replaces the default. Eligible priorities carry over when the same jobs remain available.
The list applies to this round only. **Reset priorities** clears your applications. Saved job
preferences for other modes stay intact. Normal eligibility and fallback rules still apply.
Reservations are checked again on late join. Ghost roles and admin-created characters are separate.

## Prepare the operation

1. In **Setup**, pause the lobby if needed. Use the selector beside **Apply** to choose the planet, platoons and ships
   before maps load. These controls use the existing round commands, which stop the current vote.
2. Enter a briefing. Keep the current roster, add any missing marine roles or start an empty draft.
   In **Roles**, enable **Only these roles** to close other station jobs.
3. Select **Add role**, search by name or ID, and filter by side. Select a result and choose **Use this role**.
   New roles have no player limit until you enable **Limit players**. Leave accounts blank for an open role.
   For a reserved role, use **Add to role** on connected accounts or paste names or account UUIDs.
   Separate names with spaces, newlines or commas. Offline accounts require UUIDs.
4. Set the lock duration in minutes from publication. Zero keeps a reservation until round cleanup.
   Re-publishing the same roster and duration keeps its original deadline. Minimum playtime is an
   additional threshold in overall minutes. Existing role bans, requirements and event codes still apply.
5. Search for a rank or starting gear ID. Open **Edit equipment** to customize a humanoid role. Search by name or ID, check the icon,
   choose a slot and add the item. Wearable slots replace the selected preset's item or the job's regular
   platoon gear. Use `hand` and `pack` to add supplies. Pick **Apply changes** to return to the role.
   Custom kits skip personal loadouts. Job specials and identity setup still run. Use items that fit the
   selected slots. Items that cannot be equipped or carried may be discarded.
   Choose normal deployment, planet world coordinates or carrier grid coordinates. Nonexistent grids,
   space and blocked tiles fall back to the normal spawn and report an admin alert.
6. Use **Save role** for each job. In **Review & launch**, check the roster, then choose
   **Publish to players**. A PvE roster needs at least one role. **Reload published** discards local
   changes. Start the timer when players are ready.

## Event setup

Open **Event setup** inside the operation menu to manage group codes or adjust live job limits.
The switch at the top activates event rules immediately. Use **Roles** to set limits on the published
roster before launch. A group code does not override individual reservations or eligibility.

## Spreadsheet import

For an eight-player starter squad, copy all four lines of [squad.tsv](squad.tsv) into **Paste roster**.
All slots start open. Select the squad leader row, select a connected account, choose **Add to role**,
then save the draft role and publish. A lock duration of zero holds that slot for the account all round.

**Copy roster** exports the current draft. **Paste roster** replaces it with tab-separated rows without a
header. Include job ID and the player limit. Use -1 for no limit. Other columns are optional in this order.

| Job | Slots | Accounts | Lock minutes | Minimum minutes | Rank | Gear | Destination | X | Y | Item edits |
| --- | ---: | --- | ---: | ---: | --- | --- | --- | ---: | ---: | --- |
| AU14JobGOVFORSquadSergeant | 1 | SquadLead | 0 | 120 | RMCRankSergeant | | Default | 0 | 0 | pocket1=Pen,pack=Paper |
| AU14JobGOVFORSquadRifleman | 8 | | 0 | 0 | | | Default | 0 | 0 | |

The optional final column accepts up to 24 comma-separated `slot=itemID` edits. Use each clothing slot
only once. You can repeat `hand` or `pack`. Identity cards are reserved for job setup.
Use `Default`, `Planet`, `GovforShip` or `OpforShip`. Replace the sample account with a connected
username or UUID. The clipboard contains the private roster. The public briefing omits account details.
Save the exported rows outside the game to reuse them after a restart.

## Direct the scene

**Human AI squads** opens `cmu-squads`. In **Deploy**, choose a preset or pick up to twelve soldiers
individually. Choose the outfit, behavior and location. **Give orders to** switches between a whole
squad and one soldier. **Inspect** only changes whose activity you see. **Behavior** includes aim
presets, tactics and patrol controls. Select the whole squad for automatic patrol or cooperation.

In **Targets**, search for a living player by account or character name. **Use player position for
an order** sends the next movement order to that location without tracking the player.
**Focus fire** marks that body as a priority target on the same map.
The designation can make a neutral contact hostile. Squadmates, ignored entities and explicitly friendly
factions remain protected. Agents still have to perceive their target. **Clear** restores normal priorities.
A body change does not transfer the designation.

PvE skips automatic threats and scheduled third parties. After round start,
open **GM tools → Show manual spawns**. Pick **Threat** for a threat without a win rule or **Third party**
for immediate open ghost roles. Search, choose one result, then press **Spawn now**. The selection resets
after each spawn. Direct calls from gameplay systems and explicit admin commands remain separate. **Hold round end** suppresses automatic endings during
the scene. Release the hold when ready. The normal admin round controls remain available.

## Linux instance

The deployment source is `cmss13-devs/ColonialMarines14-PvE`, branch `pve`. The package workflow builds
a Linux x64 server with its client embedded for Hybrid ACZ. It does not publish to the live CDN.
For a local package use a clean checkout with the pinned recursive submodules and .NET 10.

```sh
git switch pve
git submodule update --init --recursive
dotnet run --project Content.Packaging -c Release -- server --platform linux-x64 --hybrid-acz
```

On the SS14 host the separate Compose project lives in `/srv/ss14-systems/cm14-pve`.
It uses the existing Watchdog image as a .NET runtime, with its own process, network, content,
SQLite data and configuration. It requires authenticated connections and does not advertise on the hub.
Players can use `ss14s://cmu.cm-ss13.com/pve` in Direct Connect. The shared HTTPS proxy strips
`/pve` when forwarding launcher requests to the dedicated instance. Port 1213 handles direct
launcher connections over TCP and gameplay over UDP. The main game has a separate route.

For HTTPS, set `PVE_GAME_ADDRESS` in the host's `.env` to `udp://<public-game-address>:1213`.
The launcher reads this from `/pve/info` to reach the game outside the HTTP proxy. Leave it unset
only for a direct connection on a single address and port. The proxy must preserve request and
response headers for `/pve/manifest.txt` and `/pve/download` and disable caching for these paths.

Copy `compose.yml` and `server.toml` into that directory. Keep `PVE_HOST_USER` in the host’s private
`.env` file and set it to the authenticated host username. Set `PVE_REVISION` there to the full packaged
commit ID. Extract the server archive into `releases/<commit>` and mark `Robust.Server` executable.
The data directory must be writable by UID 1654. First setup or a planned update uses the following commands
from the PvE directory, after checking that the instance is empty.

```sh
docker compose config --quiet
docker compose up -d --no-build
docker compose ps
curl -fsS http://127.0.0.1:1213/status
curl -fsS http://127.0.0.1:1213/info
```

For rollback select the previous release ID and recreate only this project. Keep the data directory and
back it up before updates that change database migrations. The main Watchdog stack requires no restart.
