// Keys 1 and 2 (or the bot) choose what the soldier holds.
void PickTool(Controls Wants)
{
    if (Wants.Tool != 0 && Wants.Tool != Tool) Tool = Wants.Tool;
}
