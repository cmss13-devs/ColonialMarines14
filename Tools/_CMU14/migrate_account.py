"""Reviewed, offline migration from a separate CM14 profile to a verified Wizden UUID.

See Docs/client-compatibility.md. Preview is the default. The PostgreSQL receipt
lets a retry finish the broker update without ever applying game data twice.
"""

import argparse
import json
import os
from urllib.parse import unquote, urlsplit
from uuid import UUID

import psycopg
import pymysql
from psycopg import sql
from psycopg.types.json import Jsonb


def require(condition, message):
    if not condition:
        raise ValueError(message)


def slots_for(source, occupied, limit):
    """Keep existing slot numbers where possible. Never replace a character."""
    require(
        limit > 0 and all(0 <= i < limit for i in occupied), "Invalid target slot limit"
    )
    require(len(source) + len(occupied) <= limit, "Not enough free character slots")
    result = {i: i for i in source if 0 <= i < limit and i not in occupied}
    free = iter(sorted(set(range(limit)) - occupied - set(result)))
    for i in sorted(set(source) - set(result)):
        result[i] = next(free)
    return result


def preferences(pg, old, new, limit):
    prefs = dict(
        pg.execute(
            "SELECT user_id, preference_id FROM preference WHERE user_id IN (%s,%s)",
            (old, new),
        )
    )
    if old not in prefs:
        return {}
    origin = prefs[old]
    destination = prefs.get(new)

    def slots(key):
        return {
            r[0]
            for r in pg.execute(
                "SELECT slot FROM profile WHERE preference_id=%s", (key,)
            )
        }

    mapping = slots_for(slots(origin), slots(destination), limit)
    if destination is None:
        require(
            all(i == j for i, j in mapping.items()), "Source slots exceed server limit"
        )
        pg.execute(
            "UPDATE preference SET user_id=%s WHERE preference_id=%s", (new, origin)
        )
    else:
        # Preserve profile IDs and all dependent loadouts, jobs and traits.
        for before, after in mapping.items():
            pg.execute(
                "UPDATE profile SET preference_id=%s, slot=%s WHERE preference_id=%s AND slot=%s",
                (destination, after, origin, before),
            )
        pg.execute(
            """
            UPDATE preference t SET construction_favorites=ARRAY(
                SELECT DISTINCT unnest(t.construction_favorites || s.construction_favorites))
            FROM preference s WHERE t.preference_id=%s AND s.preference_id=%s
        """,
            (destination, origin),
        )
        pg.execute("DELETE FROM preference WHERE preference_id=%s", (origin,))
    return mapping


def migrate_game(pg, old, new, limit, reviewed):
    # The source player row stays for historical connection logs and foreign keys.
    # Elevated roles and third-party entitlements require separate adjudication.
    require(
        pg.execute("SELECT 1 FROM player WHERE user_id=%s", (old,)).fetchone(),
        "CM player missing. Verify the game database and resolve unused profiles separately.",
    )
    for table, column in (
        ("admin", "user_id"),
        ("server_ban_exemption", "user_id"),
        ("whitelist", "user_id"),
        ("role_whitelists", "player_user_id"),
        ("yautja_clan_member", "player_user_id"),
        ("yautja_clan_petition", "player_user_id"),
        ("rmc_patrons", "player_id"),
        ("rmc_role_timer_excludes", "player_id"),
    ):
        query = sql.SQL("SELECT 1 FROM {} WHERE {}=%s LIMIT 1").format(
            sql.Identifier(table), sql.Identifier(column)
        )
        require(
            not pg.execute(query, (old,)).fetchone(), f"Review {table} before migrating"
        )
    require(
        not pg.execute(
            """
        SELECT 1 FROM player WHERE user_id=%s AND
        (yautja_rank IS NOT NULL OR yautja_whitelist_flags<>0)
    """,
            (old,),
        ).fetchone(),
        "Review Yautja permissions before migrating",
    )
    require(
        not pg.execute(
            """
        SELECT 1 FROM admin WHERE user_id=%s
        UNION ALL SELECT 1 FROM server_ban_exemption WHERE user_id=%s
    """,
            (new, new),
        ).fetchone(),
        "Review privileged destination before migrating",
    )
    require(
        pg.execute(
            "SELECT count(*) FROM rmc_linked_accounts WHERE player_id IN (%s,%s)",
            (old, new),
        ).fetchone()[0]
        <= 1,
        "Review conflicting Discord links before migrating",
    )

    tracks = pg.execute(
        """
        SELECT a.tracker, a.time_spent, b.time_spent FROM play_time a
        LEFT JOIN play_time b ON b.player_id=%s AND b.tracker=a.tracker
        WHERE a.player_id=%s ORDER BY a.tracker
    """,
        (new, old),
    ).fetchall()
    overlap = [name for name, _, time in tracks if time is not None]
    print("Trackers (CM, Wizden)", [(k, str(a), str(b)) for k, a, b in tracks])
    require(
        not overlap or reviewed,
        "Review overlapping trackers before summing independent playtime",
    )
    pg.execute(
        """
        INSERT INTO player (user_id, first_seen_time, last_seen_time, last_seen_address,
                            last_seen_user_name, cmu_playtime_hidden, yautja_whitelist_flags)
        SELECT %s, first_seen_time, last_seen_time, last_seen_address,
               last_seen_user_name, cmu_playtime_hidden, 0 FROM player WHERE user_id=%s
        ON CONFLICT (user_id) DO UPDATE SET
            first_seen_time=least(player.first_seen_time, excluded.first_seen_time),
            cmu_playtime_hidden=player.cmu_playtime_hidden OR excluded.cmu_playtime_hidden
    """,
        (new, old),
    )
    source_preferences = pg.execute(
        """
        SELECT selected_character_slot, admin_ooc_color FROM preference WHERE user_id=%s
    """,
        (old,),
    ).fetchone()
    mapping = preferences(pg, old, new, limit)
    pg.execute(
        """
        UPDATE play_time t SET time_spent=t.time_spent+s.time_spent FROM play_time s
        WHERE s.player_id=%s AND t.player_id=%s AND s.tracker=t.tracker
    """,
        (old, new),
    )
    pg.execute(
        """
        DELETE FROM play_time s USING play_time t
        WHERE s.player_id=%s AND t.player_id=%s AND s.tracker=t.tracker
    """,
        (old, new),
    )
    pg.execute("UPDATE play_time SET player_id=%s WHERE player_id=%s", (new, old))
    pg.execute(
        """
        INSERT INTO player_round(players_id, rounds_id)
        SELECT t.player_id, r.rounds_id FROM player s
        JOIN player_round r ON r.players_id=s.player_id JOIN player t ON t.user_id=%s
        WHERE s.user_id=%s ON CONFLICT DO NOTHING
    """,
        (new, old),
    )
    pg.execute(
        "DELETE FROM player_round WHERE players_id=(SELECT player_id FROM player WHERE user_id=%s)",
        (old,),
    )
    pg.execute(
        """
        INSERT INTO rmc_player_stats(player_id, parasite_infects)
        SELECT %s, parasite_infects FROM rmc_player_stats WHERE player_id=%s
        ON CONFLICT (player_id) DO UPDATE SET
            parasite_infects=rmc_player_stats.parasite_infects+excluded.parasite_infects
    """,
        (new, old),
    )
    pg.execute("DELETE FROM rmc_player_stats WHERE player_id=%s", (old,))
    # Preserve both bans and moderation history. Leave authorship and raw logs intact.
    pg.execute(
        """
        INSERT INTO ban_player(user_id,ban_id)
        SELECT %s,b.ban_id FROM ban_player b WHERE b.user_id=%s AND NOT EXISTS
          (SELECT 1 FROM ban_player t WHERE t.ban_id=b.ban_id AND t.user_id=%s)
    """,
        (new, old, new),
    )
    pg.execute(
        """INSERT INTO blacklist(user_id) SELECT %s FROM blacklist
                  WHERE user_id=%s ON CONFLICT DO NOTHING""",
        (new, old),
    )
    # Keep the destination layout active and retain any conflicting source layouts in the receipt.
    layouts = dict(
        pg.execute(
            """
        DELETE FROM rmc_player_action_order a USING rmc_player_action_order b
        WHERE a.player_id=%s AND b.player_id=%s
          AND a.rmc_player_action_order_id=b.rmc_player_action_order_id
        RETURNING a.rmc_player_action_order_id, a.actions
    """,
            (old, new),
        )
    )
    for table, column in (
        ("admin_notes", "player_user_id"),
        ("admin_messages", "player_user_id"),
        ("admin_watchlists", "player_user_id"),
        ("rmc_chat_bans", "player_id"),
        ("rmc_commendations", "receiver_id"),
        ("rmc_commendations", "giver_id"),
        ("rmc_linked_accounts", "player_id"),
        ("rmc_player_action_order", "player_id"),
    ):
        # Unique collisions abort the transaction instead of discarding either row.
        stmt = sql.SQL("UPDATE {} SET {key}=%s WHERE {key}=%s").format(
            sql.Identifier(table), key=sql.Identifier(column)
        )
        pg.execute(stmt, (new, old))
    pg.execute("DELETE FROM rmc_linking_codes WHERE player_id IN (%s,%s)", (old, new))
    return {
        "slots": mapping,
        "trackers": {k: [str(a), str(b)] for k, a, b in tracks},
        "source_preferences": source_preferences,
        "source_layouts": layouts,
    }


def migrate(
    pg,
    broker,
    owner,
    old,
    new,
    *,
    limit,
    reviewer,
    backup="",
    apply=False,
    sum_times=False,
):
    require(
        old != new and all(x.int for x in (owner, old, new)), "Invalid identity pair"
    )
    require(not apply or reviewer.strip(), "Record the reviewer or change request")
    require(
        not apply or backup.strip(), "Record the backup reference for both databases"
    )
    pg.execute("SET TRANSACTION ISOLATION LEVEL SERIALIZABLE")
    pg.execute("SET LOCAL lock_timeout = '5s'")
    pg.execute("SET LOCAL search_path = pg_catalog, public, pg_temp")
    require(
        not pg.execute("""
        SELECT 1 FROM pg_stat_activity WHERE datname=current_database()
        AND pid<>pg_backend_pid() AND backend_type='client backend'
    """).fetchone(),
        "Stop game writers and close other database sessions first",
    )
    with broker.cursor() as cur:
        cur.execute(
            """
            SELECT 1 FROM ss14_identities WHERE cm_user_id=%s AND ss14_user_id=%s
              AND source='cm' AND suspended AND pending_user_id=%s
              AND last_login_at > NOW() - INTERVAL 15 MINUTE FOR UPDATE
        """,
            (str(owner), str(old), str(new)),
        )
        require(
            cur.fetchone(),
            "No recent matching migration request. Retry a linked CM launch first.",
        )
        cur.execute(
            """
            UPDATE ss14_identities SET source='wizden', ss14_user_id=%s, user_name=NULL,
              pending_user_id=NULL, next_check_at=NULL, suspended=TRUE WHERE cm_user_id=%s
        """,
            (str(new), str(owner)),
        )
        for table in ("ss14_launch_tickets", "ss14_sessions"):
            cur.execute(
                f"DELETE FROM {table} WHERE ss14_user_id IN (%s,%s)",
                (str(old), str(new)),
            )

        pg.execute("""
            CREATE TABLE IF NOT EXISTS public.cm14_account_migrations (
              old_id uuid PRIMARY KEY, new_id uuid UNIQUE NOT NULL, owner uuid UNIQUE NOT NULL,
              reviewed_by text NOT NULL, migrated_at timestamptz DEFAULT now(), details jsonb NOT NULL)
        """)
        receipt = pg.execute(
            """SELECT new_id,owner,details FROM cm14_account_migrations
                                WHERE old_id=%s FOR UPDATE""",
            (old,),
        ).fetchone()
        if receipt:
            require(
                receipt[:2] == (new, owner),
                "A different migration already moved this account",
            )
            details = receipt[2]
        else:
            details = migrate_game(pg, old, new, limit, sum_times or not apply)
            details["backup"] = backup
            pg.execute(
                """INSERT INTO cm14_account_migrations(old_id,new_id,owner,reviewed_by,details)
                          VALUES (%s,%s,%s,%s,%s)""",
                (old, new, owner, reviewer, Jsonb(details)),
            )
        pg.execute("SET CONSTRAINTS ALL IMMEDIATE")
        print(json.dumps(details))
        if apply:
            pg.commit()
            # If this fails, the CM profile stays locked. Re-run the exact pair.
            broker.commit()
        else:
            pg.rollback()
            broker.rollback()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("owner", "old", "new"):
        parser.add_argument(name, type=UUID)
    parser.add_argument(
        "--slots", type=int, required=True, help="Server game.maxcharacterslots"
    )
    parser.add_argument("--reviewer", default="")
    parser.add_argument(
        "--backup-ref", default="", help="Identifier of the paired database backups"
    )
    parser.add_argument("--sum-independent-times", action="store_true")
    parser.add_argument(
        "--apply", action="store_true", help="Commit after review and backup"
    )
    args = parser.parse_args()
    url = urlsplit(os.environ["CM14_MYSQL_URL"])
    require(
        url.scheme == "mysql" and url.hostname and url.path.strip("/"),
        "Invalid CM API database URL",
    )
    local = ("localhost", "127.0.0.1", "::1")
    dsn = os.environ["CM14_PG_DSN"]
    options = psycopg.conninfo.conninfo_to_dict(dsn)
    require(
        options.get("host") in local or options.get("sslmode") == "verify-full",
        "Use a local PostgreSQL tunnel or sslmode=verify-full",
    )
    require(url.hostname in local, "Use a local tunnel to the CM API database")
    with (
        psycopg.connect(dsn) as pg,
        pymysql.connect(
            host=url.hostname,
            port=url.port or 3306,
            database=url.path.strip("/"),
            user=unquote(url.username or ""),
            password=unquote(url.password or ""),
            autocommit=False,
        ) as broker,
    ):
        migrate(
            pg,
            broker,
            args.owner,
            args.old,
            args.new,
            limit=args.slots,
            reviewer=args.reviewer,
            backup=args.backup_ref,
            apply=args.apply,
            sum_times=args.sum_independent_times,
        )
    print(
        "Committed. Verify the original link at next sign-in."
        if args.apply
        else "Preview rolled back."
    )


if __name__ == "__main__":
    main()
