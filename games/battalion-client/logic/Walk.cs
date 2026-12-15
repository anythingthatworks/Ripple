// The horizontal velocity a body on foot reaches this frame: walking or sprinting along the wished direction, quick to
// change on the ground and slow in the air (slow: a fraction of those speeds, crawling or dragging a man).
Vector3 Walk(Vector3 velocity, bool onFloor, Vector2 move, bool sprint, float yaw, float dt, float slow = 1)
{
    const float WalkSpeed = 5f, SprintSpeed = 8.5f;
    Vector3 right = new Vector3(MathF.Cos(yaw), 0, -MathF.Sin(yaw));
    Vector3 wish = right * move.X + Forward(yaw) * move.Y;
    float speed = (sprint && move != Vector2.Zero ? SprintSpeed : WalkSpeed) * slow;
    Vector3 target = wish == Vector3.Zero ? Vector3.Zero : Vector3.Normalize(wish) * speed;
    float step = (onFloor ? 12f : 2f) * speed * dt;
    return new Vector3(Toward(velocity.X, target.X, step), 0, Toward(velocity.Z, target.Z, step));
}
