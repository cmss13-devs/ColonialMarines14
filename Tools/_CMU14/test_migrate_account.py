"""Run with unittest. CM14_TEST_PG_DSN enables the temporary-table tests."""

import os
import unittest
from datetime import timedelta
from uuid import uuid4

import psycopg
from migrate_account import migrate_game, slots_for


class SlotTests(unittest.TestCase):
    def test_reserve_nonconflicting_slots_first(self):
        self.assertEqual(slots_for({0, 1, 4}, {0, 3}, 5), {0: 2, 1: 1, 4: 4})

    def test_no_overwrite_if_full(self):
        with self.assertRaisesRegex(ValueError, "Not enough"):
            slots_for({0}, {0, 1}, 2)


# Model the columns used by the tool, including the deferred selected-character FK.
SCHEMA = """
CREATE TEMP TABLE player (
    player_id serial PRIMARY KEY, user_id uuid UNIQUE, first_seen_time timestamptz,
    last_seen_time timestamptz, last_seen_address inet, last_seen_user_name text,
    cmu_playtime_hidden bool, yautja_rank int, yautja_whitelist_flags int DEFAULT 0);
CREATE TEMP TABLE preference (
    preference_id int PRIMARY KEY, user_id uuid UNIQUE, selected_character_slot int,
    admin_ooc_color text, construction_favorites text[]);
CREATE TEMP TABLE profile (
    profile_id int PRIMARY KEY, slot int, preference_id int REFERENCES preference ON DELETE CASCADE,
    UNIQUE(slot, preference_id));
ALTER TABLE preference ADD FOREIGN KEY (selected_character_slot, preference_id)
    REFERENCES profile(slot, preference_id) DEFERRABLE INITIALLY DEFERRED;
CREATE TEMP TABLE play_time (player_id uuid, tracker text, time_spent interval, UNIQUE(player_id, tracker));
CREATE TEMP TABLE admin (user_id uuid);
CREATE TEMP TABLE server_ban_exemption (user_id uuid);
CREATE TEMP TABLE whitelist (user_id uuid);
CREATE TEMP TABLE role_whitelists (player_user_id uuid);
CREATE TEMP TABLE yautja_clan_member (player_user_id uuid);
CREATE TEMP TABLE yautja_clan_petition (player_user_id uuid);
CREATE TEMP TABLE rmc_patrons (player_id uuid);
CREATE TEMP TABLE rmc_role_timer_excludes (player_id uuid);
CREATE TEMP TABLE player_round (players_id int, rounds_id int, PRIMARY KEY(players_id,rounds_id));
CREATE TEMP TABLE rmc_player_stats (player_id uuid PRIMARY KEY, parasite_infects int);
CREATE TEMP TABLE ban_player (user_id uuid, ban_id int, UNIQUE(user_id,ban_id));
CREATE TEMP TABLE blacklist (user_id uuid PRIMARY KEY);
CREATE TEMP TABLE admin_notes (player_user_id uuid);
CREATE TEMP TABLE admin_messages (player_user_id uuid);
CREATE TEMP TABLE admin_watchlists (player_user_id uuid);
CREATE TEMP TABLE rmc_chat_bans (player_id uuid);
CREATE TEMP TABLE rmc_commendations (giver_id uuid, receiver_id uuid);
CREATE TEMP TABLE rmc_linked_accounts (player_id uuid PRIMARY KEY);
CREATE TEMP TABLE rmc_player_action_order (
    player_id uuid, rmc_player_action_order_id text, actions text[],
    PRIMARY KEY(player_id,rmc_player_action_order_id));
CREATE TEMP TABLE rmc_linking_codes (player_id uuid);
"""


def seed(pg, old, new):
    for i, uid in enumerate([old, new], 1):
        pg.execute(
            "INSERT INTO player(user_id,cmu_playtime_hidden) VALUES (%s,%s)",
            (uid, i == 1),
        )
        pg.execute(
            "INSERT INTO preference VALUES (%s,%s,0,'blue',%s)", (i, uid, [str(i)])
        )
        pg.execute("INSERT INTO profile VALUES (%s,0,%s)", (i, i))
        pg.execute(
            "INSERT INTO play_time VALUES (%s,'Overall',%s)", (uid, timedelta(hours=i))
        )
        pg.execute("INSERT INTO player_round VALUES (%s,5)", (i,))
        pg.execute(
            "INSERT INTO rmc_player_action_order VALUES (%s,'a',%s)", (uid, [str(i)])
        )
        pg.execute("INSERT INTO rmc_player_stats VALUES (%s,%s)", (uid, i))
    pg.execute("INSERT INTO play_time VALUES (%s,'Marine','1 hour')", (old,))
    pg.execute("INSERT INTO ban_player VALUES (%s,42)", (old,))
    pg.execute("INSERT INTO blacklist VALUES (%s)", (old,))
    pg.execute("INSERT INTO admin_notes VALUES (%s)", (old,))
    pg.execute("INSERT INTO rmc_linking_codes VALUES (%s)", (old,))


@unittest.skipUnless(
    os.environ.get("CM14_TEST_PG_DSN"), "Set CM14_TEST_PG_DSN for PostgreSQL tests"
)
class MigrationTests(unittest.TestCase):
    def setUp(self):
        self.pg = psycopg.connect(os.environ["CM14_TEST_PG_DSN"])
        self.addCleanup(self.pg.close)
        self.pg.execute("SET LOCAL search_path=pg_temp,pg_catalog")
        self.pg.execute(SCHEMA)
        self.old, self.new = uuid4(), uuid4()
        seed(self.pg, self.old, self.new)

    def test_overlapping_accounts(self):
        pg = self.pg
        with self.assertRaisesRegex(ValueError, "overlapping"):
            migrate_game(pg, self.old, self.new, 2, False)
        details = migrate_game(pg, self.old, self.new, 2, True)
        pg.execute("SET CONSTRAINTS ALL IMMEDIATE")
        self.assertEqual(details["slots"], {0: 1})
        self.assertEqual(details["source_layouts"], {"a": ["1"]})
        self.assertEqual(
            pg.execute("SELECT * FROM profile ORDER BY slot").fetchall(),
            [(2, 0, 2), (1, 1, 2)],
        )
        self.assertEqual(
            set(
                pg.execute("SELECT construction_favorites FROM preference").fetchone()[
                    0
                ]
            ),
            {"1", "2"},
        )
        self.assertEqual(
            dict(
                pg.execute(
                    "SELECT tracker,time_spent FROM play_time WHERE player_id=%s",
                    (self.new,),
                )
            ),
            {"Overall": timedelta(hours=3), "Marine": timedelta(hours=1)},
        )
        self.assertEqual(
            pg.execute("SELECT * FROM rmc_player_stats").fetchall(), [(self.new, 3)]
        )
        self.assertEqual(pg.execute("SELECT * FROM player_round").fetchall(), [(2, 5)])
        self.assertTrue(
            pg.execute(
                "SELECT cmu_playtime_hidden FROM player WHERE user_id=%s", (self.new,)
            ).fetchone()[0]
        )
        self.assertEqual(
            pg.execute("SELECT * FROM admin_notes").fetchall(), [(self.new,)]
        )
        self.assertEqual(pg.execute("SELECT count(*) FROM ban_player").fetchone()[0], 2)
        self.assertEqual(pg.execute("SELECT count(*) FROM blacklist").fetchone()[0], 2)
        self.assertFalse(pg.execute("SELECT * FROM rmc_linking_codes").fetchall())

    def test_privileges_require_review(self):
        self.pg.execute("INSERT INTO admin VALUES (%s)", (self.old,))
        with self.assertRaisesRegex(ValueError, "Review admin"):
            migrate_game(self.pg, self.old, self.new, 2, True)

    def test_unused_wizden_account(self):
        target = uuid4()
        migrate_game(self.pg, self.old, target, 2, False)
        self.pg.execute("SET CONSTRAINTS ALL IMMEDIATE")
        self.assertEqual(
            self.pg.execute(
                "SELECT user_id FROM preference WHERE preference_id=1"
            ).fetchone(),
            (target,),
        )


if __name__ == "__main__":
    unittest.main()
