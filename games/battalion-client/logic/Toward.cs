float Toward(float from, float to, float step) => MathF.Abs(to - from) <= step ? to : from + MathF.Sign(to - from) * step;
