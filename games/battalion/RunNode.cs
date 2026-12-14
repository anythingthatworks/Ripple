// One decision node: its test (ok, and a note of the values it looked at) and, when ok, its action (a plan, or null).
(bool Ok, PlanState Plan, string Note) RunNode(World w, ref UnitState u, Ctx k, string id)
{
    Config c = w.C;
    UnitState me = u;
    switch (id)
    {
        case "retreat":
        {
            bool hurt = NeedsRecover(w, u);
            return (hurt, hurt ? RetreatTo(w, NearestRecoverSite(w, u), "recover strength") : null, $"strength {BattalionStrength(w, u):0}% vs {c.HurtBelow * 100:0}%");
        }
        case "resupply":
        {
            bool dry = NeedsSupply(w, u);
            return (dry, dry ? RetreatTo(w, NearestDepot(w, u.Side, u.Tile), "resupply") : null, $"supply {BattalionSupply(w, u) * 100:0}% vs {c.DryBelow * 100:0}%");
        }
        case "engage":
        {
            // stop where it is and fire on the nearest seen enemy its weapons reach
            Contact best = k.CombatKnown.Where(e => e.Seen && Hdist(w.M, me.Tile, e.Tile) <= RangeOf(w, me.Type, me.Tile, e.Tile))
                .OrderBy(e => Hdist(w.M, me.Tile, e.Tile)).ThenBy(e => e.Id).FirstOrDefault();
            if (best is null) return (false, null, "no seen enemy in range");
            return (true, new PlanState { Kind = "fire", Target = best.Id, Why = $"stop and fire at #{best.Id} {best.Type} ({Hdist(w.M, u.Tile, best.Tile)} hexes)" }, $"#{best.Id} in range");
        }
        case "withdraw":
        {
            Facts f = FactsOf(w, u, k);
            float odds = f.Odds * (1 + (u.Type == UnitType.Inf ? u.Entrench : 0)); // cover counts
            bool ok = odds < c.BreakOdds;
            string note = $"odds {Odds(odds)} vs badly outnumbered {c.BreakOdds}{(u.Entrench > 0 && u.Type == UnitType.Inf ? $" (dug in ×{1 + u.Entrench:0.#})" : "")}";
            if (!ok) return (false, null, note);
            int rear = NearestEntry(w, u.Side, u.Tile);
            int best = SearchHex(w, u, k, rear, h =>
            {
                if (h == me.Tile) return true;
                if (AdvanceOf(w, me.Side, h) > AdvanceOf(w, me.Side, me.Tile)) return false;
                foreach (Contact e in k.CombatKnown) if (Hdist(w.M, h, e.Tile) < Hdist(w.M, me.Tile, e.Tile)) return false;
                return true;
            }, -1);
            return (true, best >= 0 && best != u.Tile ? new PlanState { Kind = "retreat", Dest = best, Safe = true, Why = $"withdraw at odds {Odds(odds)}" } : null, note);
        }
        case "dodge":
        {
            float a = ArtHitRecently(w, u);
            bool dir = DirectThreatHere(w, u, k);
            bool dug = u.Type == UnitType.Inf && u.Entrench >= 0.5f;
            bool ok = a > 0 && !dir && !dug;
            string note = $"artillery damage {a:0.#}, direct-fire enemy in reach {dir}";
            if (!ok) return (false, null, note);
            int goal = u.Objective >= 0 ? u.Objective : NearestEntry(w, u.Side, u.Tile);
            int best = SearchHex(w, u, k, goal, h =>
            {
                if (Hdist(w.M, h, me.Tile) < 8) return false;
                foreach (Contact e in k.CombatKnown) if (Hdist(w.M, h, e.Tile) < Hdist(w.M, me.Tile, e.Tile) - 2) return false;
                return true;
            }, -1);
            return (true, best >= 0 ? new PlanState { Kind = "relocate", Dest = best, Why = $"dodge artillery to {Tn(w, best)}" } : null, note);
        }
        case "scoot":
        {
            int bats = k.Known.Count(e => e.Type == UnitType.Art);
            bool hit = ArtHitRecently(w, u) > 0;
            bool ok = hit || (bats > 0 && u.Volleys >= c.ScootAfter);
            string note = $"hit by artillery {hit}, volleys {u.Volleys}, enemy batteries known {bats}";
            if (!ok) return (false, null, note);
            int goal = u.Objective >= 0 ? u.Objective : u.Tile;
            int best = SearchHex(w, u, k, goal, h => Hdist(w.M, h, me.Tile) >= 8 && !Exposed(w, h, k), -1);
            if (best < 0) return (true, null, note);
            u.Volleys = 0;
            return (true, new PlanState { Kind = "relocate", Dest = best, Why = $"shoot and scoot to {Tn(w, best)}" }, note);
        }
        case "counterbattery":
        {
            TypeCfg art = Tc(w, UnitType.Art);
            Contact[] bats = k.Known.Where(e => e.Type == UnitType.Art && !e.Heard).ToArray();
            if (bats.Length == 0) return (false, null, $"no spotted battery (heard {k.Heard.Count(e => e.Type == UnitType.Art)})");
            bool safeHere = !Exposed(w, u.Tile, k) && w.F[u.Side].Th[u.Tile] <= art.MaxThreat;
            Contact[] inRange = bats.Where(b => ArtCanHit(w, me.Tile, b.Tile)).ToArray();
            if (safeHere && inRange.Length > 0 && !AbandonedNear(w, u, u.Tile))
                return (true, new PlanState { Kind = "counterbattery", Dest = u.Tile, Target = inRange[0].Id, Why = $"counter-battery on #{inRange[0].Id}" }, "fire from here");
            int bestH = -1, bestD = int.MaxValue, bestB = -1;
            foreach (int h in InRadius(w.M, u.Tile, art.SafeSearch))
            {
                if (!FreeFor(w, u, h) || AbandonedNear(w, u, h) || Exposed(w, h, k) || w.F[u.Side].Th[h] > art.MaxThreat) continue;
                Contact b = bats.FirstOrDefault(x => ArtCanHit(w, h, x.Tile));
                if (b is null) continue;
                int d = Hdist(w.M, u.Tile, h);
                if (d < bestD) { bestD = d; bestH = h; bestB = b.Id; }
            }
            if (bestH < 0) return (false, null, "no safe hex in range");
            return (true, new PlanState { Kind = "counterbattery", Dest = bestH, Target = bestB, Why = $"counter-battery on #{bestB}" }, "move then fire");
        }
        case "attack":
            return u.Type switch
            {
                UnitType.Inf => AttackInf(w, u, k),
                UnitType.Tank => AttackTank(w, u, k),
                _ => AttackArt(w, u, k),
            };
        case "objective":
        {
            string note = $"objective {Tn(w, u.Objective)}";
            if (u.Objective < 0) return (false, null, note);
            if (u.Type == UnitType.Art)
            {
                int best = SearchHex(w, u, k, u.Objective, h => !Exposed(w, h, k) || h == me.Tile, u.Objective);
                return (true, new PlanState { Kind = "deploy", Dest = best >= 0 ? best : u.Objective, Why = "battery position" }, note);
            }
            return (true, new PlanState { Kind = "goal", Dynamic = true, Dest = u.Objective, Why = "following objective" }, note);
        }
        // ---- supply trucks
        case "orphan":
        {
            bool gone = !HasUnit(w, u.Owner);
            if (!gone) return (false, null, $"platoon #{u.Owner} alive");
            int d = NearestEntry(w, u.Side, u.Tile);
            return (true, new PlanState { Kind = "disband", Dest = d, Why = $"platoon lost: back to entry road {Tn(w, d)}" }, "platoon destroyed");
        }
        case "threat":
        {
            int ne = NearestEnemyDist(w, k, u.Tile);
            if (c.NoDamage) return (false, null, "nothing hurts");
            if (ne > (u.P.Kind == "deliver" && !u.P.Done ? c.LogDeliverFlee : c.LogFleeRadius)) return (false, null, $"nearest enemy {ne}");
            int d = TruckSpot(w, u, k);
            if (d >= 0) return (true, d == u.Tile ? null : new PlanState { Kind = "flee", Dest = d, Why = "threatened" }, $"nearest enemy {ne}");
            int home = NearestDepot(w, u.Side, u.Tile);
            return (true, home >= 0 && Hdist(w.M, home, u.Tile) > 1 ? new PlanState { Kind = "flee", Dest = home, StopAdj = true, Why = "threatened" } : null, $"nearest enemy {ne}");
        }
        case "empty":
        {
            if (u.Cargo >= CargoMax(w, u) * c.LogReloadFrac) return (false, null, $"cargo {u.Cargo:0}");
            int d = NearestEntrySafe(w, u.Side, u.Tile);
            return (true, d >= 0 ? new PlanState { Kind = "resupply", Dest = d, StopAdj = true, Why = $"load at {Tn(w, d)}" } : null, $"cargo {u.Cargo:0}");
        }
        case "deliver":
        {
            if (!HasUnit(w, u.Owner)) return (false, null, "no platoon");
            UnitState o = Un(w, NeediestSquad(w, u.Owner));
            float max = Tc(w, o.Type).MaxSupply;
            float need = max > 0 ? o.Supply / max : 1;
            if (need >= c.LogDeliverBelow) return (false, null, $"platoon supply {need:0.00}");
            bool ok = Hdist(w.M, u.Tile, o.Tile) <= 1 || PathFor(w, u, o.Tile, true, true, u.Tile) is not null;
            return (ok, ok ? new PlanState { Kind = "deliver", Dest = o.Tile, Target = o.Id, Follow = true, StopAdj = true, Why = $"deliver to #{o.Id}" } : null,
                ok ? $"platoon supply {need:0.00}" : "no safe route");
        }
        case "standby":
        {
            if (u.Cargo < CargoMax(w, u) - 0.01f) // only when the supply point is close by: otherwise it stays with its battalion until nearly empty
            {
                int d = NearestEntrySafe(w, u.Side, u.Tile);
                if (d >= 0 && Hdist(w.M, d, u.Tile) <= c.LogWaitDist) return (true, new PlanState { Kind = "resupply", Dest = d, StopAdj = true, Why = "top up" }, "top up");
            }
            if (!HasUnit(w, u.Owner)) return (true, new PlanState { Kind = "wait", Until = w.T + 10, Why = "no platoon" }, "no platoon");
            int best = TruckSpot(w, u, k);
            return (true, best >= 0 ? new PlanState { Kind = "standby", Dest = best, Why = "wait behind platoon" } : new PlanState { Kind = "wait", Until = w.T + 10, Why = "no safe waiting hex" }, "standby");
        }
    }
    return (false, null, "unknown node");
}
