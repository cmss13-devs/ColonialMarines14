# CM14 and Wizden compatibility

Both clients must be able to play on the same advertised CM14 server. The
following checks describe the release target. They also cover work still
needed in the launcher, account portal and authentication broker.

## Preserve the player's CM14 history

CM14 [loads and saves each playtime tracker by player UUID](../Content.Server/Database/ServerDbBase.cs#L615).
Reusing the same verified SS14 UUID with the same CM14 database preserves
overall and role hours. It does not import Steam hours or time on other
servers. [Connection handling](../Content.Server/Connection/ConnectionManager.cs#L166)
also saves the supplied account name as the last-seen name. Returning a CM
ckey on one route and a Wizden name on the other can make that name alternate.

The [CM14 account broker](https://github.com/cmss13-devs/cm-api-rs/pull/9)
uses CM13's existing Authentik connections. Set up the trusted `ss14` source
and check the UUID mapping using the broker README before enabling the launcher.
Returning players should open **CM account settings**, link their original
Space Station 14 account under **Linked Accounts**, then choose **Check link
and join** in the launcher. Steam users must sign in to the same CM account.
Players already using Wizden can continue to do so independently.

| Situation | Required behavior |
| --- | --- |
| Returning Wizden player | Verify control of both accounts through trusted sign-in flows. Bind the immutable CM account ID to the verified Wizden UUID before issuing a ticket. Enforce uniqueness in both directions. |
| New CM-only player | Persist a distinct UUID once. A Steam persona change, ckey rename or new linked login method must leave that UUID intact. |
| Existing CM-only player links later | Check both UUIDs for existing data. If either has history, hold the change for an audited migration with a backup and rollback plan. Changing a broker row alone leaves data behind. |
| Conflicting, revoked or changed link | Stop issuing tickets for the disputed UUID, invalidate outstanding tickets and require verification. Preserve the records. Never silently switch UUIDs or issue a fresh identity to bypass restrictions. |

Do not infer ownership from usernames, email, IP or hardware IDs. A public
profile lookup only supplies display data. For any approved migration, pause
writes for both IDs, reconcile each tracker without double counting, preserve
characters, preferences, bans, notes and audit history, and review privileged
access separately. Verify the result on both routes before resuming play.

## Keep names current

1. At linking, fetch the authoritative SS14 account name by verified UUID.
   For linked players, use it consistently for launcher identity, session
   confirmation and admin lookups. Keep the CM ckey and Steam persona separate
   from the account name and in-character names.
2. The broker schedules the next check 24 hours after success. It processes
   one due account every five seconds, retrying failures after 15 minutes.
   Accounts inactive for 30 days rejoin the queue on the next CM login.
   The last verified name can be displayed until the next successful check.
3. Query the authoritative Wizden service directly by UUID. The existing
   [player locator](../Content.Server/Administration/PlayerLocator.cs#L111)
   checks online and local records first, so it can return the stale name.
   Reject mismatched UUIDs and stale responses after a link change. Keep the
   last verified name during a transient outage if authentication still
   succeeds. A cached profile cannot authorize a login.
4. Apply renames on the next session after refresh. Keep previous names in
   restricted history, subject to retention rules. If a name is reused or
   ambiguous, require UUID confirmation for moderation and permissions.

## Migrate a separate CM14 history

Routine switching between linked logins requires **no migration**. Use
[the offline tool](../Tools/_CMU14/migrate_account.py) only for a player who
started a separate CM profile and then linked their Wizden account. It supports
the CM14 PostgreSQL schema and the CM API MariaDB schema with verified links.
Rehearse on restored copies before use. The operator needs the Python packages
`psycopg[binary]` and `PyMySQL`. Set `CM14_PG_DSN` to the game connection
string and `CM14_MYSQL_URL` to the broker database URL. Use local tunnels
or PostgreSQL with `sslmode=verify-full`. Keep credentials out of shell history.

1. Have the player link and retry a CM launch. The broker suspends that
   profile and records the verified pair for 15 minutes. Independently check
   the original CM owner and both histories. Read `cm_user_id`, `ss14_user_id`
   and `pending_user_id` from the same suspended `source='cm'` row, in that
   order. A different target requires investigation. Verify that the link
   is still current before applying.
2. Stop game writers and logins on both routes, close other game database
   sessions, and take restorable paired backups. Keep account changes paused.
   Use the actual `game.maxcharacterslots` value. Preview runs the changes
   inside transactions and rolls them back. PostgreSQL sequences may advance.

   ```text
   python Tools/_CMU14/migrate_account.py OWNER_UUID CM_GAME_UUID WIZDEN_UUID --slots 50
   ```

3. Review the slot mapping and each tracker. Both characters survive a slot
   conflict if there is room. The destination's selected character, OOC color
   and conflicting action layouts stay active. The receipt retains the other
   settings. Favorites are combined. The tool carries over privacy, round
   participation, stats, commendations, notes and restrictions. The old player
   record and historical logs remain for audit. It stops on insufficient slots,
   missing source players, conflicting Discord links or flagged privileges.
   Resolve those cases separately. Check permissions and external entitlements
   with staff before restoring access.
4. Repeat the command with `--apply --reviewer CHANGE_ID --backup-ref SNAPSHOT_ID`.
   If the same tracker exists on both profiles, the tool refuses to commit
   unless you add `--sum-independent-times`. Use it only after verifying
   independent hours. Reconcile duplicated history manually first.
5. Keep writes paused through verification. PostgreSQL commits first and records
   `public.cm14_account_migrations`. If MariaDB fails, inspect both sides and
   retry the same pair. The receipt prevents double counting. If the proof has
   expired, renew it from the same account while game connections remain closed.
   After both commits the broker requires fresh verification on the next CM
   login. Verify the same UUID through both routes. If rollback is necessary,
   restore both backups together before reopening the server.

Run `python Tools/_CMU14/test_migrate_account.py` for slot tests. Set
`CM14_TEST_PG_DSN` to a disposable PostgreSQL database to include temporary
table tests for overlapping profiles, privileges and a new destination.

## Verify changes on staging

Record the server build, engine versions, content revisions, launcher,
download source and login route. Use test accounts and redact credentials.

- **Mixed round.** Join two distinct users simultaneously, one via stock
  Wizden and one via CM14. Check lobby, spawn, movement, prediction, combat,
  UI, reconnect and round restart. Compare the server's `/status` with the
  hub after refresh. Allow for [configured admin exclusions](../Content.Server/GameTicking/GameTicker.StatusShell.cs#L47).
- **Same player.** Switch sequentially between Wizden, linked CM browser
  login and linked Steam login. Verify one UUID, saved slots, overall and role
  time, unlocks, whitelist, moderation restrictions and leaderboard privacy.
  Check that duplicate logins cannot double-credit time.
- **Names and links.** Exercise a rename on each provider, name reuse, a late
  link with two histories, conflicting links, unlinking and a lookup outage.
  Confirm no new player record, lost time or unintended access on a rename.
- **Distribution and failure.** Test a clean install and update through each
  supported distribution route. Check stale builds, invalid downloads,
  expired or reused tickets and unavailable services. Preserve verification
  and the independent Wizden route. Never forward credentials to a CDN.
