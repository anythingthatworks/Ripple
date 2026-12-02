// What the bot keeps between frames: how long it has been stuck, reversing, or waiting to press E again, and when it last
// asked what it can see.
record BotMemory(float StuckT, float ReverseT, float WaitT, float LookedAt);
