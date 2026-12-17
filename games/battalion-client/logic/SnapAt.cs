// The lased spot the pilot's guns are on this frame (zero when none), for the helmet display's lock box.
[Output] Vector3 SnapAt => SnapTo?.Point ?? Vector3.Zero;
