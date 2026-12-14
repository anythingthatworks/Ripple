// How deep (metres) a trench of a stage is. With the earth thrown up along its edges (TrenchLip) a finished one is chest high: a man standing in it fires over it, crouching he is hidden.
float TrenchDepth(int stage) => stage switch { 0 => 0, 1 => 0.45f, 2 => 0.8f, _ => 1.0f };
