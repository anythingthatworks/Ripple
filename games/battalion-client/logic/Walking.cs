// The body walks under the player's control: on foot, or on its feet aboard the dropship.
bool Walking => (Seat == 0 || Seat == 6) && !Down;
