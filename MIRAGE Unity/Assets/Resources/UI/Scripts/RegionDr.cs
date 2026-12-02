using System;
using System.Collections.Generic;

/// <summary>
/// Combined opacity + blur diminished-reality setting of one body region (see <see cref="BodyParts"/> regions).
/// Both axes are 0..1 where 0 = no DR and 1 = full DR:
///  - <see cref="Opacity"/>: 1 removes the region completely (inpainting shows through), 0 leaves it untouched.
///    The Opacity effect stores the opacity of the OBJECT, which is 1 - Opacity.
///  - <see cref="Blur"/>: 0 = no blur, 1 = strongest blur (sigma 16, radius capped at 30, the limits of the Gaussian blur effect).
///  - <see cref="OutlinePx"/>: thickness of the existing Outline effect in pixels (0 = none, up to <see cref="MaxOutlinePx"/>).
/// The setting is stored in presets as regular Opacity / GaussianBlur / Outline effects (the outline thickness in the effect's width field).
/// </summary>
public class RegionDr
{
    public const float MaxBlurRadius = 30f;
    public const float MaxBlurSigma = 16f;

    /// <summary>DR strength of the opacity effect (0 = none, 1 = region removed)</summary>
    public float Opacity { get; private set; }
    /// <summary>DR strength of the blur effect (0 = none, 1 = strongest blur)</summary>
    public float Blur { get; private set; }

    /// <summary>Largest outline thickness in pixels</summary>
    public const int MaxOutlinePx = 50;
    public static readonly float[] OutlineColor = { 1f, 1f, 1f, 1f };

    /// <summary>Outline thickness in pixels, drawn outside of the region (0 = no outline)</summary>
    public int OutlinePx { get; private set; }

    public bool IsIdentity => Opacity <= 0f && Blur <= 0f && OutlinePx <= 0;

    public void Set(float opacity, float blur)
    {
        Opacity = Quantize(opacity);
        Blur = Quantize(blur);
    }

    public void SetOutline(float pixels)
    {
        OutlinePx = float.IsNaN(pixels) ? 0 : (int)Math.Round(Math.Min(MaxOutlinePx, Math.Max(0f, pixels)));
    }

    public static float BlurSigma(float blur) => MaxBlurSigma * Quantize(blur);

    /// <summary>Radius covering 3 sigma, as the blur effect uses a truncated kernel</summary>
    public static int BlurRadius(float blur)
    {
        float sigma = BlurSigma(blur);
        return (int)Math.Min(MaxBlurRadius, Math.Max(1.0, Math.Ceiling(3.0 * sigma)));
    }

    /// <summary>Effects to store/apply. Axes at 0 emit nothing, so an untouched region costs no inpainting or blur pass.</summary>
    public List<MiragePresetEffect> ToEffects()
    {
        var effects = new List<MiragePresetEffect>();
        if (Opacity > 0f)
            effects.Add(new MiragePresetEffect { effect = "Opacity", minimum = 0, maximum = 100, rgba = new[] { 1f, 1f, 1f, 1f - Opacity } });
        if (Blur > 0f)
            effects.Add(new MiragePresetEffect
            {
                effect = "GaussianBlur", minimum = 0, maximum = 100,
                rgba = new[] { BlurRadius(Blur) / 255f, BlurSigma(Blur) / 255f, 1f, 1f }
            });
        if (OutlinePx > 0)
            effects.Add(new MiragePresetEffect
            {
                effect = "Outline", minimum = 0, maximum = 100, rgba = (float[])OutlineColor.Clone(), width = OutlinePx
            });
        return effects;
    }

    /// <summary>Restore from stored effects; effects other than Opacity and GaussianBlur are ignored.</summary>
    public void Load(IEnumerable<MiragePresetEffect> effects)
    {
        float opacity = 0f, blur = 0f, outline = 0f;
        foreach (var effect in effects)
        {
            if (effect.rgba == null || effect.rgba.Length != 4) continue;
            if (effect.effect == "Opacity") opacity = 1f - effect.rgba[3];
            else if (effect.effect == "GaussianBlur") blur = effect.rgba[1] * 255f / MaxBlurSigma;
            else if (effect.effect == "Outline") outline = effect.width;
        }
        Set(opacity, blur);
        SetOutline(outline);
    }

    private static float Quantize(float value)
    {
        if (float.IsNaN(value)) return 0f;
        return (float)(Math.Round(Math.Min(1f, Math.Max(0f, value)) * 100.0) / 100.0);
    }
}
