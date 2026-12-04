// How far a round fired at speed (m/s) falls over distance d (metres): what to aim above a target.
float Drop(float d, float speed) => 0.5f * 9.8f * (d / speed) * (d / speed);
