string LatestNote => new[] { ShotNote, KitNote, CareNote, DragNote }.MaxBy(n => n.At) is { } n && Time - n.At < 2.5f ? n.Text : "";
