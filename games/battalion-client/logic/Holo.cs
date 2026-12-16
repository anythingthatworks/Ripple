// What the host shows of the hologram map.
[Output] HoloCmd Holo => new(HoloOut, HoloCursor, HoloOut && Wants.Fire && Time - HoloPressAt > HoloTap, HoloCenter, HoloZoom, HoloYaw, HoloTilt);
