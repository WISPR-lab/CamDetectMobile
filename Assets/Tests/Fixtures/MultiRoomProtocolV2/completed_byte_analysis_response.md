# Completed byte-volume response regression

`completed_byte_analysis_response.json` is derived from the retained completed
response in the 2026-09-15 interrupted phone archive, whose SHA-256 is
`e0e6865abbc2588fe3b9410c4ff36e52216dbd09693f2c5abff7e139ee654b40`.
Session/request IDs, waiting-policy hash and device identifiers are replaced with
fixture values. Diagnostic fields/types/counts, quality, device decisions and TBD
count are preserved. The original archive and six buffered rows are unchanged.

The four new diagnostic fields are an optional complete group. The current
server adds them together after loading byte-volume signals. Pending/failed
jobs, early timing rejection and historical count responses may omit them.
When present, the byte total is a nonnegative signed 64-bit integer; the three
identity strings must match the byte metric constants and enclosing result.
The existing session scope validator additionally binds that result to its
frozen negotiated metric. No unknown keys or count fallback are accepted.

`MultiRoomAnalysisDiagnosticsTests` checks the retained fixture and launches
`Tools/Generate-AnalysisResponseContract.py` against the sibling detection-server.
That generator writes synthetic immutable signal files in an isolated temporary
directory and calls the real loader, classifiers, analysis and compact emitter.
No gateway, capture, session database or live request is used. Configure
`CAMDETECT_CONTRACT_PYTHON` to a Python environment with the server's numpy,
scipy and statsmodels dependencies before running the Unity contract test.
`RetainedByteResultReachesSchedulerAsUnresolvedWithoutParsingInterruption` uses
the authored study scene, parser, session and coordinator with simulated native
and transport boundaries; only scope IDs/indexes are rebound to that test run.
