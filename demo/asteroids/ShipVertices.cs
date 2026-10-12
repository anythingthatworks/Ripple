// Nose, left and right corners of the ship's triangle.
(Vector2 Nose, Vector2 Left, Vector2 Right) ShipVertices(Vector2 position, float rotation) =>
    (position + Heading(rotation) * 16,
     position + Heading(rotation + 2.5f) * 12,
     position + Heading(rotation - 2.5f) * 12);
