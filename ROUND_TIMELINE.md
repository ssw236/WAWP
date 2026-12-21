# Round timeline and map review

## What the player sees

During the match, a narrow row between the teams shows completed rounds. Each tile has a round number and W or L, with a dash for a result WAWP missed. The score remains visible. The live board stays readable at 1200 × 650 without scrolling.

After the match, open Recent matches, choose a game and select a round in the existing divider. The round view replaces the scoreboard until Back or Escape. A map sits on the left and a chronological event list on the right. Selecting an event highlights its marker. Previous and Next step through events, and selecting another round keeps the map open. Keep the selected round when returning to the scoreboard.

## First release — live results

Use the local presence samples WAWP already reads in LiveMatch.GetLocalGameStateAsync. Feed the same score into a small tracker scoped to the active account and match ID. Keep rendering separate from score collection. Never use the presence polling time as a kill or plant timestamp.

| Observation | Display |
| --- | --- |
| First observation is 0–0 | Empty strip |
| Join at 6–4 | Ten unknown results, with the correct totals |
| 6–4 becomes 7–4 | W in round 11 |
| 7–4 becomes 7–5 | L in round 12 |
| 7–5 repeats or a sample is missing | No change |
| 7–5 becomes 8–6 | Two unknown results. The order is unknowable. |
| A score decreases | Hold the last good score and recheck the match identity and next sample |
| Dodge, account switch or new match ID | Discard the previous live state |

Keep the player's team perspective through side swaps. Allow overtime without a fixed round cap. Group rounds by half only when the mode's rules are known. Hide the strip in modes without round wins. Use the existing panel height budget by tightening header gaps and keeping the strip on one line. Test at 1200 × 650, 1280 × 720, 1536 × 754 and 1920 × 1030.

## Second release — completed round events

1. Validate a small set of anonymized completed-match responses before adding fields. RecentMatches.ParseSummary currently keeps winners and aggregates hit counts and damage. Check what each mode actually returns for event times, kills, assists, weapons, spike plants, defuses, explosion outcomes and location snapshots.
2. Extend SavedGame with optional rounds. Keep the old RoundResults string usable when event data is missing. Use the existing per-match player keys for links between events and scoreboard rows. Save no raw responses or additional account identifiers.
3. Match finished data to the exact game before replacing provisional results. Sort by round number and event time within that round. Deduplicate repeated events and preserve simultaneous events. Keep events without a timestamp in an untimed section. Never assign a position based on the nearest unrelated event.
4. Reuse the current five-game local cache and its atomic replacement. Retry delayed results through normal history refreshes and respect existing rate limits. Opening a saved round must work offline.

## Third release — map review

Cache a top-down map image by UUID alongside its calibrated transform. VapiMaps already has DisplayIcon, XMultiplier, YMultiplier, XScalarToAdd and YScalarToAdd. Verify the image and coordinate conventions against known sites before using them. The wide lobby artwork is unsuitable for positioning markers.

- Check axis order, rotation and scaling on at least three maps, including a three-site map. Account for letterboxing and resize. If calibration fails, keep the event list and omit markers.
- Mark the victim location for a kill, the spike location for a plant or defuse, and player locations only when supplied with that event. Use distinct shapes, labels and team colours. Separate overlapping markers on selection.
- Show the event time, available participants and weapon in the event list. A time slider steps between recorded snapshots. Never interpolate an unobserved route or expose enemy positions during play.
- Test partial data, duplicate kills, missing map art, old saves, delayed final results, draws, remakes, overtime, surrender, reconnects and keyboard navigation. Verify that a player with a hidden name stays hidden.

## Definition of done

The live strip agrees with the displayed score wherever the order is known. Completed rounds reconcile to saved results. A player can select a round, inspect each recorded event and return to the same scoreboard without a network request. Unknown times, locations and outcomes are clearly identified.
