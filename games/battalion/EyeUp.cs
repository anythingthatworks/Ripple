// How high above his feet a soldier holds his weapon: standing, crouching, prone.
float EyeUp(int stance) => stance switch { 0 => 1.4f, 1 => 0.95f, _ => 0.35f };
