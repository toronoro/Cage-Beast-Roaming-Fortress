using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Meitou.Data.Characters;
using Meitou.Simulation;
using Meitou.Simulation.Movement;

namespace CageBeastMobile;

// Our saddle and all six passengers follow the same animated back bone.
internal sealed class PackPose(AnimationSystem? animations)
{
    readonly List<AnimationLayer> frames = [];
    readonly List<ActiveLayer> layers = [];
    Matrix4x4[] skin = [];
    long tick = -1;
    CharacterId last = CharacterId.None;
    Matrix4x4 matrix = Matrix4x4.Identity;
    // Unlike a per-tick position this also follows the renderer's interpolated ragdoll palette.
    internal DrawAnchor? DrawAt(World w, int slot, Vector3 bindPoint, Quaternion facing)
    {
        var beast = w.Characters.Cold(slot);
        if (beast?.Appearance == null || animations?.Rigs?.For(beast.Appearance)?.Rig is not { } rig || rig.Handle("Bip01 Spine3") != 15) return null;
        var inverse = rig.BindRotationInverse[15];
        return new DrawAnchor(w.Characters.IdOf(slot), "Bip01 Spine3", Vector3.Transform(bindPoint - rig.BindPosition[15], inverse), inverse * facing);
    }

    internal Matrix4x4 At(World w, int slot, CharacterCold cold)
    {
        var id = w.Characters.IdOf(slot);
        if (last == id && w.Tick == tick) return matrix;
        last = id; tick = w.Tick; matrix = Matrix4x4.Identity;
        var rigs = animations?.Rigs;
        if (rigs == null || cold.Appearance == null || rigs.For(cold.Appearance) is not { } setup || setup.Rig.BoneCount <= 15) return matrix;
        var rig = setup.Rig; if(rig.Handle("Bip01 Spine3") != 15) throw new InvalidOperationException("R4 requires Cage Beast Spine3 handle 15"); frames.Clear(); layers.Clear();
        if (cold.Animation is { } a)
            foreach (var layer in animations!.Publish(a, frames))
                if (rig.Layer(rigs.Database, layer.Name, setup.Animal) is { } def)
                    layers.Add(new(def, MathF.Max(0, layer.Time), layer.Weight));
        foreach (var (def, time) in setup.Fixed) layers.Add(new(def, time, 1));
        if (skin.Length < rig.BoneCount) skin = new Matrix4x4[rig.BoneCount];
        var scratch = rig.Rent();
        try { scratch.Pose(setup.Shape, CollectionsMarshal.AsSpan(layers), skin, w.SystemOf<Meitou.Simulation.Ragdolls.RagdollSystem>()?.Publish(id)); matrix = skin[15]; }
        finally { rig.Return(scratch); }
        return matrix;
    }
}
