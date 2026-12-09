// Who has the dropship's stations: the client ids of the pilot and the left and right door gunners (-1: free). Anyone else
// aboard walks around the bay or sits on a bench (their seat is in Pose).
record CraftSeats(int Pilot, int GunL, int GunR);
