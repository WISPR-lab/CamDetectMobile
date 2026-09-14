# Graph-guided waiting (waiting policy 2)

The participant instruction is: **While waiting, please stay in the safe area.**

The graph contains every configured space and every confirmed undirected relationship.
Solid lines are doorway/open-boundary connections. Dashed lines are visibility or
pass-through context; a dashed relationship alone does not establish walkable access.
The relationship list names each connection type explicitly. This is a schematic
connection graph, not a geometric floor plan or a location sensor.

For each planned round, the fixed ROI set is R. The safe-area set is every configured
space outside R, including future-round targets and session-wide non-target spaces.
A resolved ROI stays in R until the round changes. Current action highlighting is
additional context and does not change R or the immutable action channel map.
**Safe area means outside this round's targets, not verified camera-free.**

Before recording, review connections, use **Edit pairs** to correct relationships,
then preview each round with **Previous round** and **Next round**. The same graph
and node positions appear during cooldown and idle. **View space graph**, pan and
zoom only change presentation; they do not pause timers or change command ownership.
Missing safe-area representation or doorway access is a setup limitation, not a
reason to fabricate an outside space or cross another current-round ROI.

Start study creates the server session and confirms capture startup before the
existing 300-second cooldown. No arrival confirmation is requested. The matching
entry tap starts the current ROI action. The matching second tap ends it after exit,
using the accepted observed timestamp, and begins the existing completion-based idle
deadline automatically. All live target channels return to zero. Exact waiting
location remains unknown; compliance is a declared protocol assumption associated
with the accepted exit, not a self-report or sensor-verified quiet interval.

Reported mistakes retain invalid windows and the existing explicit retry/safe-stop
behavior. A retry is an error recovery action, not arrival evidence. Existing timing,
four-valid-action requirements, checkpoint tails, clock checks and analysis policy 2
remain in force. Statistical policy 2 and waiting policy 2 are separate identifiers.

Historical waiting policy 1 experiments retain their specific waiting space,
return-route and self-report meanings. Their stored manifests, outboxes, hashes and
replay results must not be rewritten to claim this new assumption.

Implementation note: the earlier production connection review only displayed a
text list. The inherited Version A `AreaGraph` objects were decorative fixed 1–5
chips without configured-node or relationship bindings; readiness had no graph view.
`MultiRoomStudyGraphScenePatch.ApplyToStudyScene` adds one editable, reusable graph
to the existing scene. Only changed graph data updates its nodes and relationships;
ordinary timer ticks do not recreate them.
