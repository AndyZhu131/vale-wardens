# Indirect village task control

## Baseline and approved direction

The five-day watch and twelve-day season share a deterministic beat simulation. Three residents select local supply work from stock and the public priority, travel, collect limited supplies and carry them home. Supper consumes food and heat, spoilage limits stocks, and cold and injury reduce later work time. In the current season, construction is a single paid project with four eligible morning shifts by Ivo and a two-shift daily limit. It has no shared task lifecycle, dependency queue, or resident reservations. The season goal checks survival, final cold-spell heating, a completed project and reserves. Graywing reads visit requests locally and can prioritize rescue, stamina or relationships. Optional emotion feedback changes concern through witnessed experience.

Andy approved indirect control. The player specifies village construction, production and research, changes priority, posts individual work-role preferences and can pause dangerous work. Residents autonomously claim eligible work and continue to handle needs and reciprocal aid. The player can request or influence Graywing, which remains autonomous. Direct emergency resident commands are undecided.

## Implementation phases

1. **Preserve the baseline.** Keep the watch and the original twelve-day rules available for their replays. Add a task-enabled season and a versioned replay marker. Verify V1/V3/V4 outcomes and explicit V2 rejection, then round-trip the new command stream and event trace.
2. **Settle real work.** Add durable in-season records with stable IDs, state, rank, progress, ownership and a blocking reason. Offer Granary and Hearth, bounded food and wood batches, village care and one preservation research project gated by a completed Granary. Use one reservation per resident, one worker per local task and up to two residents per production batch. Settle claims in resident order with task rank and posting order as tie-breaks. Keep project spending at the first eligible shift and apply benefits only on physical completion. Preserve harvest, travel, carry capacity, deposit, injury, meals, heating and reciprocity. Verify eligibility and capacity, dependency ordering, insufficient materials and the per-beat conservation ledger.
3. **Handle interruptions and expose decisions.** Release claims on interrupted or ineligible work, preserve already-earned progress, and keep gathered cargo accounted for until physical delivery or loss. Cancellation releases future work and leaves consumed materials and existing cargo accounted for. Publish role preferences, task rank, forest pause/resume, and task detail in the terminal. Keep visit requests outside the task board. Verify safe withdrawal, competing claims, reassignment, denial paths and guardian refusal or higher-priority behavior.
4. **Validate play.** Run regression, task-specific and replay tests plus a recorded terminal smoke. Compare paired player playbooks under identical seeds and report task completion, actual resources, hardship, relationship events and season outcomes. Attempt the existing Unity build and runtime smoke when installed. Record evidence and remaining limits here and document the terminal controls.

This scope uses the existing four locations and twelve-day economy. The initial research effect is a modest improvement to food storage after Granary, and care uses existing injury and cold recovery instead of a new medical inventory. Player production requests are finite; the existing autonomous supply loop remains available. No graphical controls, grid, generic dependency editor, direct emergency commands, or new model integration are planned.

## Acceptance status

| Phase | Status | Evidence |
| --- | --- | --- |
| Baseline and replay | Complete | All 42 existing checks pass, including exact historical V4 trajectories, V1/V3 reconstruction and V2 archive rejection. V5 also round-trips a partial run with task arguments, event IDs and separate optional concern feedback. |
| Physical task settlement | Complete | Seed 4, task 1, claims Mara and Fen on beat 1 with two units each. Fen loses the remaining reservation on injury. The unit in Fen's pack credits the batch on rescue and deposit; a paired no-lift test consumes it at supper and frees quota. Three distinct deliveries finish the original batch on beat 22. Build and research checks account for every shift, cost and prerequisite. |
| Interruptions, control and autonomy | Complete | Tests cover one- and two-worker slots, ties, rank, role preference, travel, fatigue, cold, hunger, safety withdrawal, release, cancellation, care and Graywing declining a locally visible visit request. A terminal V5 recording replayed to beat 27 with 11 accepted orders, a duplicate rejection and matching status and trace. |
| Play and runtime verification | Complete with a fresh-build blocker | 48 simulation checks passed. Five paired playbooks completed 90 full seasons with per-beat accounting checks. The terminal build succeeded. The Unity batch editor exited 199 after its licensing client refused the connection. The final source compiled with Unity's Roslyn, the task terminal ran under Unity Mono, and a previously packaged Windows player with recompiled game scripts passed all eight Flood Watch scene outcomes. The task controls are exercised through the terminal. |

## Paired playbook results

Run `dotnet run -p:RestoreSources=. -- --task-survey` from `tests`. Seeds 0–11 and 100–105 are paired across the five scripts. Investment scripts post at the opening, choose Food at decision beat 72, and restore Balanced at beat 96. The supply scripts post at the second decision beat of days 2 and 7, choosing food if the store has fewer than four and wood otherwise. The safety script also posts care, pauses forest work after observing an injury, and resumes at the next dawn. Counts and stocks are totals across 18 runs per row.

| Playbook | Day 4 ready | Builds / research finished | Batches done | Season goals | Final food / heat | Missed meals / cold exposures / injuries | Warm final nights | Rescues / reciprocal assists / shields |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| No orders | 6 | 0 / 0 | 0 | 0 | 63 / 205 | 60 / 63 / 100 | 54 | 16 / 9 / 4 |
| Hearth | 5 | 18 / 0 | 0 | 11 | 55 / 268 | 48 / 81 / 103 | 54 | 19 / 9 / 3 |
| Granary and Preservation | 5 | 18 / 18 | 0 | 4 | 87 / 52 | 47 / 98 / 105 | 51 | 18 / 8 / 3 |
| Hearth with supply batches | 1 | 10 / 0 | 36 | 4 | 56 / 98 | 45 / 70 / 93 | 50 | 15 / 9 / 6 |
| Hearth with batches, care and forest pauses | 1 | 5 / 0 | 36 | 1 | 64 / 43 | 34 / 96 / 78 | 41 | 18 / 13 / 6 |

Both batch scripts finished every production task. Pausing forest work reduced injuries from 93 to 78 in the paired supply scripts and coincided with more cold exposure and fewer warm final nights. The added care order recorded zero completions in those natural trajectories. The targeted test verifies that a capable resident can shorten recovery when both participants are present and treatment can change a later work opportunity. The fixed 18-seed sample leaves game balance and human intervention timing unverified.

The first version has fixed batch sizes, one research option, and local recovery care. A general research tree, graphical task controls and multi-season tuning remain future scope. Direct emergency resident commands remain undecided.
