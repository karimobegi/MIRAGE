/// <summary>
/// Definition of the human body parts produced by the SCHP (Self-Correction-Human-Parsing) LIP model
/// https://github.com/GoGoDuck912/Self-Correction-Human-Parsing
///
/// Encoding of body parts in the segmentation buffer
/// -------------------------------------------------
/// The segmentation buffer (<see cref="SegmentationRunner.OutputBuffer"/>) stores one int2 per pixel: (object index, class code).
/// Without part parsing the class code is simply the YOLO class ID (0-79).
/// With part parsing, pixels of a person that were assigned to a body part get the code
///
///     code = part * <see cref="PartBase"/> + personClassId        (e.g. Face of a person: 13 * 1000 + 0 = 13000)
///
/// Effect settings use the very same encoding for their ClassID:
///  - ClassID &lt; PartBase  : the whole class, matches every pixel of that class including all of its body parts
///  - ClassID &gt;= PartBase : only that body part (exact match)
///
/// The matching logic lives in SegmentationCommon.hlsl (ClassMatches) and must be kept in sync with <see cref="Matches"/>.
///
/// Note: Left/Right follow the LIP annotation convention, i.e. they refer to the left/right of the depicted PERSON, not the viewer.
/// </summary>
public static class BodyParts
{
    /// <summary>Multiplier that separates the part index from the class ID in the encoded class code</summary>
    public const int PartBase = 1000;

    /// <summary>YOLO (COCO) class ID of a person; body parts are only parsed for this class</summary>
    public const int PersonClassId = 0;

    /// <summary>Number of labels the LIP model predicts (including background)</summary>
    public const int NumLabels = 20;

    /// <summary>Largest class code that can be produced (preset validation accepts class IDs up to this value)</summary>
    public const int MaxClassCode = (NumLabels - 1) * PartBase + PartBase - 1;

    /// <summary>LIP label indices as predicted by the SCHP model</summary>
    public const int Background = 0, Hat = 1, Hair = 2, Glove = 3, Sunglasses = 4, UpperClothes = 5, Dress = 6, Coat = 7,
                     Socks = 8, Pants = 9, Jumpsuits = 10, Scarf = 11, Skirt = 12, Face = 13, LeftArm = 14, RightArm = 15,
                     LeftLeg = 16, RightLeg = 17, LeftShoe = 18, RightShoe = 19;

    public static readonly string[] LipLabels =
    {
        "Background", "Hat", "Hair", "Glove", "Sunglasses", "Upper-clothes", "Dress", "Coat", "Socks", "Pants",
        "Jumpsuits", "Scarf", "Skirt", "Face", "Left-arm", "Right-arm", "Left-leg", "Right-leg", "Left-shoe", "Right-shoe"
    };

    /// <summary>Label map of the SCHP LIP model: label of the model -> LIP label (identity)</summary>
    public static readonly int[] LipToLip = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19 };

    /// <summary>
    /// Label map of the SegFormer ATR model (Background, Hat, Hair, Sunglasses, Upper-clothes, Skirt, Pants, Dress, Belt,
    /// Left-shoe, Right-shoe, Face, Left-leg, Right-leg, Left-arm, Right-arm, Bag, Scarf): label of the model -> LIP label.
    /// Belt and Bag have no LIP equivalent and stay plain person pixels. Glove, Socks, Coat and Jumpsuits are never predicted.
    /// </summary>
    public static readonly int[] AtrToLip = { 0, Hat, Hair, Sunglasses, UpperClothes, Skirt, Pants, Dress, 0, LeftShoe, RightShoe, Face, LeftLeg, RightLeg, LeftArm, RightArm, 0, Scarf };

    /// <summary>A UI region: a named group of LIP labels. Regions without labels are not predictable by the parsing models.</summary>
    public sealed class Region
    {
        public readonly string Name;
        public readonly int[] Parts;
        public Region(string name, params int[] parts) { Name = name; Parts = parts; }
    }

    /// <summary>
    /// The 10 body regions of Rixen et al., "Exploring Augmented Visual Alterations in Interpersonal Communication" (CHI '21):
    /// 5 skin areas (Head, Neck, Arms, Hands, Legs) and 5 non-skin areas (Glasses, Shirt, Shoes, Shorts, Watch).
    /// Neck, Hands and Watch have no label in LIP (SCHP) or ATR (SegFormer): the neck is predicted as Face (or background),
    /// hands as part of the arms, a watch as arm. They are kept here, without labels, so the mapping to the paper stays
    /// explicit; the UI hides them. Glasses only covers Sunglasses (the model does not detect clear glasses reliably).
    /// Labels not listed (Glove, Scarf) are not part of any region.
    /// </summary>
    public static readonly Region[] Regions =
    {
        new Region("Head", Face, Hair, Hat),
        new Region("Neck"),
        new Region("Arms", LeftArm, RightArm),
        new Region("Hands"),
        new Region("Legs", LeftLeg, RightLeg),
        new Region("Glasses", Sunglasses),
        new Region("Shirt", UpperClothes, Coat, Dress, Jumpsuits),
        new Region("Shoes", LeftShoe, RightShoe, Socks),
        new Region("Shorts", Pants, Skirt),
        new Region("Watch"),
    };

    /// <summary>Encode a LIP label as class code</summary>
    public static int Encode(int part, int classId = PersonClassId) => part * PartBase + classId;

    public static bool IsPartId(int classId) => classId >= PartBase;

    /// <summary>LIP label of an encoded class code (0 if the code is a plain class)</summary>
    public static int PartOf(int classCode) => classCode / PartBase;

    /// <summary>YOLO class of an encoded class code</summary>
    public static int ClassOf(int classCode) => classCode % PartBase;

    /// <summary>CPU mirror of ClassMatches in SegmentationCommon.hlsl</summary>
    public static bool Matches(int settingId, int pixelCode)
    {
        return settingId >= PartBase ? settingId == pixelCode : settingId == pixelCode % PartBase;
    }
}
