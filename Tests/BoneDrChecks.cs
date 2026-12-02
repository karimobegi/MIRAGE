using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <summary>
/// Checks of the bone-gradient DR (Skeleton, PoseTracking, BoneDrSet, preset validation) without Unity.
/// The field is evaluated with Skeleton.Evaluate, the CPU reference of BoneDrField.compute.
/// </summary>
public static class BoneDrChecks
{
    private static void Check(bool condition, string message) { if (!condition) throw new Exception("FAIL: " + message); }

    // A standing person facing the camera, about 325 px tall, in pixels of the segmentation output (person's left on the image right)
    private static readonly float[] Person =
    {
        320, 40, .95f,  326, 35, .95f,  314, 35, .95f,  334, 40, .95f,  306, 40, .95f,   // nose, eyes, ears
        350, 80, .95f,  290, 80, .95f,                                                    // shoulders L, R
        368, 140, .95f, 272, 140, .95f,                                                   // elbows
        376, 195, .95f, 264, 195, .95f,                                                   // wrists
        340, 190, .95f, 300, 190, .95f,                                                   // hips
        342, 270, .95f, 298, 270, .95f,                                                   // knees
        344, 340, .95f, 296, 340, .95f                                                    // ankles
    };
    private const float Height = 325f;

    private sealed class Field
    {
        public readonly float[] Primitives = new float[Skeleton.BoneCount * Skeleton.PrimitiveStride];
        public readonly float[] Values = new float[Skeleton.BoneCount * Skeleton.Channels];
        public readonly float[] Start = new float[Skeleton.BoneCount * Skeleton.Channels];
        public readonly float[] End = new float[Skeleton.BoneCount * Skeleton.Channels];
        public float Fade = Skeleton.DefaultFade;
        public float Softness = Skeleton.DefaultBoundarySoftness * Height;

        public Field(float[] keypoints, params (int bone, float opacity)[] bones)
        {
            Skeleton.BuildPrimitives(keypoints, 0, 0.25f, 0.5f, Primitives, 0);
            foreach (var (bone, opacity) in bones) Values[bone * Skeleton.Channels] = opacity;
            Skeleton.JointValues(Primitives, 0, Values, Start, End);
        }

        public float Opacity(float x, float y)
        {
            var result = new float[Skeleton.Channels];
            Skeleton.Evaluate(x, y, Primitives, 0, Softness, Fade, Values, Start, End, result);
            return result[0];
        }
    }

    /// <summary>Pixels of the synthetic person: inside a torso half or within 10 px of a bone</summary>
    private static IEnumerable<(int x, int y)> PersonPixels(Field field)
    {
        for (int y = 20; y < 350; y++)
            for (int x = 240; x < 400; x++)
                for (int b = 0; b < Skeleton.BoneCount; b++)
                    if (Skeleton.PrimitiveDistance(x + .5f, y + .5f, field.Primitives, b * Skeleton.PrimitiveStride) <= 10f)
                    {
                        yield return (x, y);
                        break;
                    }
    }

    /// <summary>Largest DR difference between horizontally or vertically adjacent person pixels</summary>
    private static float MaxStep(Field field)
    {
        var pixels = new HashSet<(int, int)>(PersonPixels(field));
        var values = pixels.ToDictionary(p => p, p => field.Opacity(p.Item1 + .5f, p.Item2 + .5f));
        float max = 0f;
        foreach (var p in pixels)
        {
            if (values.TryGetValue((p.Item1 + 1, p.Item2), out float right)) max = Math.Max(max, Math.Abs(right - values[p]));
            if (values.TryGetValue((p.Item1, p.Item2 + 1), out float below)) max = Math.Max(max, Math.Abs(below - values[p]));
        }
        return max;
    }

    public static string Run()
    {
        var results = new List<string>();

        // The supervisor's example: no DR at the head, full DR at the belly, no DR at the legs
        var belly = new Field(Person, (Skeleton.Belly, 1f));
        float head = belly.Opacity(320, 38), chest = belly.Opacity(320, 107.5f), spine = belly.Opacity(320, 135);
        float bellyCentre = belly.Opacity(320, 162.5f), pelvis = belly.Opacity(320, 190), thigh = belly.Opacity(341, 230), shin = belly.Opacity(343, 305);
        Check(head < 0.02f, $"head should have no DR, got {head:0.000}");
        Check(chest < 0.05f, $"chest centre should have no DR, got {chest:0.000}");
        Check(Math.Abs(spine - 0.5f) < 0.1f, $"chest/belly joint should be half way, got {spine:0.000}");
        Check(bellyCentre > 0.95f, $"belly centre should have full DR, got {bellyCentre:0.000}");
        Check(pelvis > 0.25f && pelvis < 0.42f, $"pelvis joint should be the mean of belly and thighs (1/3), got {pelvis:0.000}");
        Check(thigh < 0.05f && shin < 0.02f, $"legs should have no DR, got thigh {thigh:0.000}, shin {shin:0.000}");
        float previous = -1f;
        for (float y = 107.5f; y <= 162.5f; y += 1f)
        {
            float value = belly.Opacity(320, y);
            Check(value >= previous - 1e-4f, $"DR must rise monotonically from chest to belly centre (y {y})");
            previous = value;
        }
        results.Add($"profile head {head:0.00} / chest {chest:0.00} / joint {spine:0.00} / belly {bellyCentre:0.00} / pelvis {pelvis:0.00} / thigh {thigh:0.00}");

        // No harsh cutoffs: adjacent pixels never differ by more than 0.1 DR, also with random values on all bones
        float step = MaxStep(belly);
        Check(step < 0.1f, $"largest step between adjacent pixels {step:0.000} (belly example)");
        var random = new Random(7);
        float worst = 0f;
        for (int trial = 0; trial < 3; trial++)
        {
            var bones = Enumerable.Range(0, Skeleton.BoneCount).Select(b => (b, (float)random.NextDouble())).ToArray();
            worst = Math.Max(worst, MaxStep(new Field(Person, bones)));
        }
        Check(worst < 0.1f, $"largest step between adjacent pixels {worst:0.000} (random bone values)");
        results.Add($"max adjacent-pixel step {step:0.000} (example), {worst:0.000} (random values)");

        // Partition of unity: the same DR on every bone gives exactly that DR everywhere, for any fade
        foreach (float fade in new[] { 0.1f, 0.4f, 1f })
        {
            var uniform = new Field(Person, Enumerable.Range(0, Skeleton.BoneCount).Select(b => (b, 0.7f)).ToArray()) { Fade = fade };
            Check(PersonPixels(uniform).All(p => Math.Abs(uniform.Opacity(p.x + .5f, p.y + .5f) - 0.7f) < 1e-4f), $"uniform DR must stay 0.7 (fade {fade})");
        }

        // Fade: a smaller fade keeps the bone's own value over more of the bone
        var narrow = new Field(Person, (Skeleton.Belly, 1f)) { Fade = 0.3f };
        float quarterWide = belly.Opacity(320, 148.75f), quarterNarrow = narrow.Opacity(320, 148.75f);
        Check(quarterNarrow > 0.95f && quarterWide < 0.92f, $"fade 0.3 should hold full DR at a quarter of the belly ({quarterNarrow:0.00}), fade 1 should not ({quarterWide:0.00})");

        // Joint values: mean of the bones meeting there
        var joints = new Field(Person, (Skeleton.Chest, 1f));
        Check(Math.Abs(joints.End[Skeleton.Head * 3] - 0.25f) < 1e-5f, "neck joint = mean of head, chest and both upper arms");
        Check(Math.Abs(joints.End[Skeleton.Chest * 3] - 0.5f) < 1e-5f, "spine joint = mean of chest and belly");

        // Hidden hips (person cut off at the waist): the torso keeps half confidence, the legs disappear
        var cut = (float[])Person.Clone();
        foreach (int k in new[] { Skeleton.LeftHip, Skeleton.RightHip, Skeleton.LeftKnee, Skeleton.RightKnee, Skeleton.LeftAnkle, Skeleton.RightAnkle })
            cut[k * 3 + 2] = 0.05f;
        var upper = new Field(cut, (Skeleton.Chest, 1f));
        Check(upper.Primitives[Skeleton.Chest * Skeleton.PrimitiveStride + Skeleton.ConfidenceOffset] == Skeleton.HiddenHipConfidence, "torso confidence with hidden hips");
        Check(upper.Primitives[Skeleton.LeftThigh * Skeleton.PrimitiveStride + Skeleton.ConfidenceOffset] == 0f, "legs without visible keypoints are dropped");
        Check(upper.Opacity(320, 107.5f) > 0.95f, "chest keeps its DR without visible hips");

        // One Euro filter
        var filter = new OneEuroFilter(1f, 0.02f);
        Check(filter.Filter(5f, 0) == 5f && filter.Filter(5f, 1.0 / 30) == 5f, "constant input stays constant");
        float value1 = 0f;
        for (int i = 2; i < 62; i++) value1 = filter.Filter(10f, i / 30.0);
        Check(Math.Abs(value1 - 10f) < 0.1f, $"step input converges ({value1:0.000})");
        Check(filter.Filter(100f, 61 / 30.0) == value1, "the same timestamp again returns the previous result");
        float Lag(float beta)
        {
            var f = new OneEuroFilter(1f, beta);
            float last = 0f;
            for (int i = 0; i < 30; i++) last = f.Filter(i * 10f, i / 30.0); // 300 px/s
            return 290f - last;
        }
        Check(Lag(0.05f) < Lag(0f), "beta reduces the lag on fast motion");

        // Tracking: persons keep their track, keypoints are smoothed, lost persons fade out and are removed
        PoseDetection Detection(float x)
        {
            var d = new PoseDetection { X1 = x, Y1 = 20, X2 = x + 100, Y2 = 345, Score = 0.9f };
            for (int k = 0; k < Skeleton.KeypointCount; k++) { d.Keypoints[k * 3] = x + 50; d.Keypoints[k * 3 + 1] = 100 + k; d.Keypoints[k * 3 + 2] = 0.9f; }
            return d;
        }
        var tracker = new PoseTracker { MaxMissed = 2 };
        tracker.Update(new[] { Detection(0), Detection(300) }, 0);
        tracker.Update(new[] { Detection(306), Detection(4) }, 1.0 / 30);
        Check(tracker.Tracks.Count == 2, "moving persons keep their tracks");
        float smoothed = tracker.Tracks.First(t => t.X1 < 100).Keypoints[0];
        Check(smoothed > 50f && smoothed < 54f, $"keypoints are smoothed between frames ({smoothed:0.00})");
        tracker.Update(new[] { Detection(8) }, 2.0 / 30);
        var lost = tracker.Tracks.First(t => t.X1 > 100);
        Check(lost.Missed == 1 && Math.Abs(lost.Presence - 0.6f) < 1e-5f, "a missed person fades out");
        tracker.MarkAllMissed();
        tracker.MarkAllMissed();
        Check(tracker.Tracks.Count == 1, "a person missed for more than MaxMissed frames is removed");

        // Assignment to segmentation instances: persons only, greedy IoU, limited count
        var tracks = new PoseTracker();
        tracks.Update(new[] { Detection(0), Detection(300) }, 0);
        float[] boxes = { 352, 182, 100, 325,   50, 182, 100, 325,   200, 100, 50, 50 }; // centre x, y, width, height
        int[] labels = { 0, 0, 2 };
        var map = new int[3];
        int assigned = PoseMatching.AssignToInstances(tracks.Tracks, boxes, labels, 3, 0, 0.3f, 8, map);
        Check(assigned == 2 && map[2] == -1, "non-person instances get no pose");
        Check(tracks.Tracks[map[0]].X1 > 100 && tracks.Tracks[map[1]].X1 < 100, "poses go to the overlapping person instances");
        Check(PoseMatching.AssignToInstances(tracks.Tracks, boxes, labels, 3, 0, 0.3f, 1, map) == 1, "maximum number of persons");

        // BoneDrSet and presets
        var set = new BoneDrSet();
        set.Bones[Skeleton.Belly].Set(1f, 0.5f);
        set.Bones[Skeleton.Head].SetOutline(12);
        set.SetFade(0.4f);
        var stored = set.ToPreset();
        Check(stored.items.Count == 2 && stored.items.Any(i => i.bone == "Belly" && i.opacity == 1f && i.blur == 0.5f), "only bones with DR are stored");
        var restored = new BoneDrSet();
        restored.Load(stored);
        Check(restored.Fade == 0.4f && restored.Bones[Skeleton.Belly].Blur == 0.5f && restored.Bones[Skeleton.Head].OutlinePx == 12 &&
              restored.Bones[Skeleton.Chest].IsIdentity, "bone DR round trip");
        var values = BoneDrSet.ToValues(stored);
        Check(values[Skeleton.Belly].Opacity == 1f && Math.Abs(values[Skeleton.Belly].Blur - 0.5f) < 1e-5f && values[Skeleton.Head].Outline == 12, "values in bone order");
        Check(BoneDrSet.HasDr(stored) && !BoneDrSet.HasDr(null) && !BoneDrSet.HasDr(new BoneDrSet().ToPreset()), "HasDr");

        MiragePreset Preset(MiragePresetBones bones) => new MiragePreset
        {
            schemaVersion = MiragePreset.CurrentVersion, name = "Bones", depthUnits = "relative",
            classes = new List<MiragePresetClass>(), layers = new List<MiragePresetLayer>(), runners = new List<MiragePresetRunner>(), bones = bones
        };
        MiragePresetBones Bones(float fade, params MiragePresetBone[] items) => new MiragePresetBones { fade = fade, items = items.ToList() };
        MiragePresetBone Bone(string name, float opacity = 0.5f) => new MiragePresetBone { bone = name, opacity = opacity };
        Check(MiragePresetStore.Validate(Preset(null), out _), "presets without bones stay valid");
        Check(MiragePresetStore.Validate(Preset(stored), out _), "bone preset is valid");
        Check(!MiragePresetStore.Validate(Preset(Bones(0.5f, Bone("Tail"))), out _), "unknown bone is rejected");
        Check(!MiragePresetStore.Validate(Preset(Bones(0.5f, Bone("Belly"), Bone("Belly"))), out _), "duplicate bone is rejected");
        Check(!MiragePresetStore.Validate(Preset(Bones(0.5f, Bone("Belly", 1.5f))), out _), "out of range DR is rejected");
        Check(!MiragePresetStore.Validate(Preset(Bones(0.05f)), out _), "fade below the minimum is rejected");
        string directory = Path.Combine(Path.GetTempPath(), "mirage-bones-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new MiragePresetStore(directory);
            Check(store.TrySave("Bones", Preset(stored), out string error), "save bone preset: " + error);
            Check(store.TryLoad("Bones", out MiragePreset loaded, out error), "load bone preset: " + error);
            Check(loaded.bones != null && loaded.bones.fade == 0.4f && loaded.bones.items.Count == 2, "bone preset JSON round trip");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }

        return "PASS bone-gradient DR: " + string.Join("; ", results) +
               ". LIMIT: CPU reference of BoneDrField.compute on a synthetic pose; GPU output, pose model accuracy and visual quality need a Unity run.";
    }
}
