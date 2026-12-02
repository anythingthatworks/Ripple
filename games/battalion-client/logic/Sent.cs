// One-shot actions for the server, stamped with when they were made (the host sends each stamp once).
record Sent(float At, ImmutableArray<ClientAction> Actions);
