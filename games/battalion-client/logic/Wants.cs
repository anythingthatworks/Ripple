// This frame's controls: the bot's when this client plays itself, the person's otherwise.
Controls Wants => Args.Bot != "" ? BotControls : HumanControls;
