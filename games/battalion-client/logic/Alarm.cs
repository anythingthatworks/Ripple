// What the gunship's crew must hear now, in the middle of the screen: that it is lost, and the pilot that it is loading at home (threats are heard, not read).
string Alarm
{
    get
    {
        CraftInfo k = Server.Craft;
        if (!k.Exists) return "";
        if (k.Lost) return Seat >= 3 || Down ? "GUNSHIP DOWN - a new one is coming" : "";
        return Seat == 3 && k.Loading ? "LOADING AND REPAIRING" : "";
    }
}
