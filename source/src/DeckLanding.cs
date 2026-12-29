using System;
using System.Collections.Generic;
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Navigation;

namespace CageBeastMobile;

// Probe the carrier's walking surface, never the saddle bone or the highest floor in a column.
internal sealed class DeckLanding
{
    static readonly int[] Radii = [46, 30, 16, 64, 86, 106];
    // A lost platform also permits a free close point, including its origin if the carrier is gone.
    static readonly int[] LossRadii = [46, 30, 16, 64, 86, 106, 9, 0];
    readonly List<Vector3> placed = [];
    long lastTick = -1;
    Vector3 lastOrigin;

    internal void Reset() { lastTick = -1; placed.Clear(); }

    internal static bool Support(World w, Vector3 feet, out Vector3 from)
    {
        from = default;
        var nav = w.Walkability;
        if (!float.IsFinite(feet.LengthSquared()) || nav.AwaitsMesh(feet.X, feet.Z)) return false;
        // Only inset a capsule grazing this edge. Never choose the highest layer below a body.
        from = nav.SurfacePoint(feet, 1);
        return nav.IsOnSurface(from.X,from.Z,from.Y) && nav.LineOfSight(from,from);
    }

    internal bool TryFind(World w, Vector3 feet, float yaw, int pad, out Vector3 result, bool compact=false)
    {
        result = default;
        var nav = w.Walkability;
        if (!float.IsFinite(yaw) || !Support(w,feet,out var from)) return false;
        if (w.Tick != lastTick || from != lastOrigin) OccupiedNear(w,from);
        foreach (int radius in compact?LossRadii:Radii)
            for (int i=0; i<(radius==0?1:24); ++i)
            {
                float angle = yaw + 2*MathF.PI*(pad/7f+i*.381966f);
                float x = from.X + radius*MathF.Sin(angle), z = from.Z + radius*MathF.Cos(angle);
                if (nav.AwaitsMesh(x,z)) continue;
                if (!nav.TryStand(x,z,from.Y,out var y)) continue;
                if (Fits(nav,from,x,y,z,out result)) return true;
                // TryStand prefers the highest reachable face. Two unjoined layers can be closer than one step.
                if (y > from.Y && nav.TryStand(x,z,from.Y-NavmeshWalkability.StandRise,out float lower) && lower != y &&
                    Fits(nav,from,x,lower,z,out result)) return true;
            }
        return false;
    }

    // On a partial exit, keep clear of those who already landed (including after reload).
    // Collect nearby bodies once per group, not once per candidate point.
    void OccupiedNear(World w, Vector3 from)
    {
        lastTick=w.Tick; lastOrigin=from; placed.Clear(); var table=w.Characters;
        for (int i=0;i<table.HighWater;++i)
        {
            if (table.Cold(i) is not { ModHold:null, CarriedBy.IsNone:true }) continue;
            var p=table.Next[i].Position;
            if (Vector3.DistanceSquared(from,p)<=120*120) placed.Add(p);
        }
    }

    bool Fits(IWalkability nav, Vector3 from, float x, float y, float z, out Vector3 at)
    {
        at = new(x,y,z);
        if (!float.IsFinite(y) || y-from.Y > NavmeshWalkability.StandRise || from.Y-y > NavmeshWalkability.StandDrop ||
            !nav.IsOnSurface(x,z,y) || !nav.LineOfSight(from,at)) return false;
        foreach (var other in placed) if (Vector3.DistanceSquared(other,at) < 8*8) return false;
        placed.Add(at);
        return true;
    }
}
