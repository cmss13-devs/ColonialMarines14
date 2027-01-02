# CMU14 xeno AI diagnostics

The server keeps incident traces for NPCs using `CMURunnerCombatComponent`, including the pack castes. No admin has to arm the recorder. Taking control of a xeno suspends AI sampling.

## During a round

Run these commands in the admin console. Omit the network ID to see the whole group.

| Command | Output |
| --- | --- |
| `xenotrace incidents [netId]` | Up to 50 matching summaries from the last 256 incidents this round |
| `xenotrace dump [netId]` | Up to 100 matching decisions from the shared 4,096-sample history |
| `xenotrace on [netId]` | Stream matching decisions to the server log |
| `xenotrace off` | Stop manual streaming. Automatic recording continues. |

Use the round number and network ID together. Check the attacker's location, steering goal, counter target, damage and retreat route over several samples. A cast or a counter shows an attempt that the game accepted. Look for `damageOut` or an increase in `claws` to confirm damage. A reported death without a hit means the AI recorded no damage to a marine during that body's lifetime. An NPC can still have fired, missed, attacked a vehicle or supported a teammate.

## After a round

Open `cmu-xeno-diagnostics/round-<number>.jsonl` under the server's user data directory. Each line has an incident summary and up to 20 seconds of preceding `[xenotrace]` samples for that xeno. The server checks about four times per second, keeps a heartbeat every two seconds during quiet periods and samples death immediately. A fresh spawn has less history. Multiple causes can share a row.

| Event | Trigger |
| --- | --- |
| `DeathWithoutHit` | Death before dealing damage to a marine |
| `DeathRetreating` | Death during withdrawal or after going critical while withdrawing |
| `UnansweredFire` | At least three separate ticks of marine damage over at least 0.6 seconds without dealing damage back. A 1.5 second gap ends the burst. |
| `RollUnderFire` | Rolling in an exposed lane after a recent hit, or taking a marine hit during the roll |
| `Reversing` | Three rapid changes to nearly opposite directions during combat or retreat |
| `Stalled` | About 1.5 seconds without a useful stride during attempted movement or a blocked return |
| `FailedAbility` | Three repeated native rejections of the same action, excluding cooldown checks and successful channel starts |

The server limits repeats of each nonfatal event to once every 15 seconds per xeno. It batches disk writes about every three seconds and flushes on restart and shutdown. The recorder retains up to 30 round files. An abrupt process failure or a full write buffer can leave gaps.
