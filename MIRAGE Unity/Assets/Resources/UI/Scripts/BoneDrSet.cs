using System;
using System.Collections.Generic;

/// <summary>
/// Bone-gradient DR edited in the UI: one <see cref="RegionDr"/> (opacity, blur, outline) per bone of <see cref="Skeleton"/> and the
/// fade. Stored in presets as <see cref="MiragePresetBones"/>; applied through <see cref="PoseRunner.SetBoneDr"/>.
/// </summary>
public sealed class BoneDrSet
{
    public readonly RegionDr[] Bones = new RegionDr[Skeleton.BoneCount];

    /// <summary>Part of each half bone used for the gradient into the neighbouring bones (0.1-1, 1 = from bone centre to bone centre)</summary>
    public float Fade { get; private set; } = Skeleton.DefaultFade;

    public BoneDrSet()
    {
        for (int b = 0; b < Bones.Length; b++) Bones[b] = new RegionDr();
    }

    public bool IsIdentity
    {
        get
        {
            foreach (var bone in Bones) if (!bone.IsIdentity) return false;
            return true;
        }
    }

    public void SetFade(float fade)
    {
        if (float.IsNaN(fade)) fade = Skeleton.DefaultFade;
        Fade = (float)(Math.Round(Math.Min(Skeleton.MaxFade, Math.Max(Skeleton.MinFade, fade)) * 1000.0) / 1000.0);
    }

    public MiragePresetBones ToPreset()
    {
        var preset = new MiragePresetBones { fade = Fade, items = new List<MiragePresetBone>() };
        for (int b = 0; b < Bones.Length; b++)
        {
            if (Bones[b].IsIdentity) continue;
            preset.items.Add(new MiragePresetBone
            {
                bone = Skeleton.BoneNames[b], opacity = Bones[b].Opacity, blur = Bones[b].Blur, outline = Bones[b].OutlinePx
            });
        }
        return preset;
    }

    /// <summary>Restore from a preset; bones that are not listed get no DR</summary>
    public void Load(MiragePresetBones preset)
    {
        foreach (var bone in Bones)
        {
            bone.Set(0f, 0f);
            bone.SetOutline(0f);
        }
        SetFade(preset != null ? preset.fade : Skeleton.DefaultFade);
        if (preset?.items == null) return;
        foreach (var item in preset.items)
        {
            int index = item != null ? Skeleton.BoneIndex(item.bone) : -1;
            if (index < 0) continue;
            Bones[index].Set(item.opacity, item.blur);
            Bones[index].SetOutline(item.outline);
        }
    }

    /// <summary>DR per bone in bone order for <see cref="PoseRunner.SetBoneDr"/>. All zero for a null preset.</summary>
    public static BoneDrValue[] ToValues(MiragePresetBones preset)
    {
        var set = new BoneDrSet();
        set.Load(preset);
        var values = new BoneDrValue[Skeleton.BoneCount];
        for (int b = 0; b < values.Length; b++)
        {
            var bone = set.Bones[b];
            // The blur effect's sigma for this strength (as for body regions), expressed as 0-1 of the strongest blur
            values[b] = new BoneDrValue(bone.Opacity, RegionDr.BlurSigma(bone.Blur) / RegionDr.MaxBlurSigma, bone.OutlinePx);
        }
        return values;
    }

    public static bool HasDr(MiragePresetBones preset)
    {
        if (preset?.items == null) return false;
        foreach (var item in preset.items)
            if (item != null && (item.opacity > 0f || item.blur > 0f || item.outline > 0f)) return true;
        return false;
    }
}
