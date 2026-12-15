// Keys 1 to 4 (or the bot; 3 only for the anti-tank man) choose what the soldier holds.
void PickTool(Controls Wants)
{
    if (Wants.Tool != 0 && Wants.Tool != Tool && (Wants.Tool != 3 || Server.Me.Kit == "at")) Tool = Wants.Tool;
}
