# Known pitfalls
> Reproduced Git process and history edge cases.

- 2026-12-07. A short read from Git's stdout can precede a NUL in the first 8,000 bytes. The bounded diff reader must count bytes across all reads. Reproduced in `GitRunnerTests.Binary_detection_depends_on_the_byte_position_independent_of_pipe_reads`.
- 2026-12-07. Cancelling a blocked stdout read can leave the Git child alive when the kill runs only during the exit wait. Register cancellation before reading the streams. Reproduced in `GitRunnerTests.Cancelling_a_blocked_stdout_read_stops_the_git_child`.
- 2026-12-07. Advancing a different branch can move HEAD from position 2 to 3 in `git log --date-order` even when the HEAD hash stays fixed. The tab checks the loaded rows for HEAD after probing its position.
