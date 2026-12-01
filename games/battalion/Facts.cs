// The facts every v3 node reads: odds = friendly power within OddsRadius ÷ enemy power that can hit this hex (or is near),
// including damage from unseen fire; hurt and dry with hysteresis; in contact; dug in.
record struct Facts(float Odds, float Fr, float En, float Unseen, bool Hurt, bool Dry, bool InContact, bool DugIn);
