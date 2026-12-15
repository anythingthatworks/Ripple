// What the gunship's crew must hear now, in the middle of the screen (the pilot gets the threats; everyone hears that it is lost).
string Alarm
{
    get
    {
        CraftInfo k = Server.Craft;
        if (!k.Exists) return "";
        if (k.Lost) return Seat >= 3 || Down ? "GUNSHIP DOWN - a new one is coming" : "";
        if (Seat != 3) return "";
        bool blink = (int)(Time * 4) % 2 == 0;
        return k.Lock switch
        {
            2 => blink ? "!! MISSILE !!  get low behind the ground   F flares" : "",
            3 => "GEPARD FIRING ON YOU",
            1 => blink ? "RADAR LOCK  - too high, get under 150 m" : "",
            _ => k.Loading ? "LOADING AND REPAIRING" : "",
        };
    }
}
