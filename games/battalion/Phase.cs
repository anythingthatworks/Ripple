// Which frame of the AI tick this is. At 20 frames a second (--tick-rate 20) a tick is 10 frames = TickDt (0.5 s), and each
// phase of the testbed's tick runs in its own frame, in the testbed's order, so every phase sees the last one's results.
// Sent to clients, so they draw bodies exactly where this frame has them.
[Output] int Phase = 0;
