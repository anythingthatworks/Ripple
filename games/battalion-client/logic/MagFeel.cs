// What a magazine feels like in the hand: no count, only its weight.
string MagFeel(int rounds, int cap) => rounds <= 0 ? "empty" : rounds * 10 <= cap ? "nearly empty" : rounds * 10 <= cap * 4 ? "light"
    : rounds * 10 <= cap * 7 ? "about half" : rounds < cap ? "heavy" : "full";
