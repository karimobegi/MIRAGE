using System;
using System.Collections;
using System.Collections.Generic;
using Unity.InferenceEngine;
using UnityEngine;

/// <summary>
/// Human body part parsing. Supported models (see <see cref="PartParsingProfile"/>, detected automatically):
///  - SCHP (Self-Correction-Human-Parsing, LIP dataset, 20 labels, ResNet-101): most accurate, heavy (~150 GFLOPs per person)
///    https://github.com/GoGoDuck912/Self-Correction-Human-Parsing
///  - SegFormer-B0 clothes/body parts (ATR dataset, 18 labels): several times faster, coarser
///    https://huggingface.co/mattmdjaga/segformer_b0_clothes
/// Both are mapped onto the same body part IDs (<see cref="BodyParts"/>), so UI, presets and effects do not depend on the model.
///
/// This is an OPTIONAL stage that refines the output of the <see cref="YOLOSegmentationRunner"/>: every pixel YOLO assigned to a person
/// is additionally labelled with a body part (face, hair, upper clothes, arms, ...). See <see cref="BodyParts"/> for the encoding.
/// All existing effects keep working, they just read <see cref="SegmentationRunner.ActiveOutputBuffer"/>.
///
/// Setup (same as for YOLO, MI-GAN and Depth): add the PartParsing prefab to the scene (e.g. below the "Models" object)
/// and assign the ONNX to its Model Asset field. See Models/SCHP/README.md.
/// Without a model assigned (or without the prefab) MIRAGE works exactly as before and the body part UI is hidden.
///
/// How it works (executed by the <see cref="Pipeline"/> for each frame after segmentation, only while a body part is selected):
/// 1. The YOLO instance buffer is copied into <see cref="RefinedBuffer"/>.
/// 2. The <see cref="MaxPersons"/> largest persons are cropped out of the camera frame (square crop around the bounding box,
///    black padding, as in the SCHP preprocessing) by <c>PartParsing.compute</c>. SCHP was trained on person-centred crops,
///    running it on the whole frame is much less accurate for small persons.
/// 3. All crops are processed in ONE batched inference. The model graph is extended to upscale the logits of the SCHP fusion head
///    to crop resolution and to take the arg-max, so only an int label map is produced - it never leaves the GPU.
/// 4. The labels are written into the buffer, but ONLY for pixels belonging to the instance the crop was made for,
///    so neighbouring persons that are visible in a crop do not leak into each other.
///
/// Because the pipeline processes one immutable camera snapshot at a time, the result is always aligned with the segmentation and depth
/// of the same frame.
/// </summary>
public enum PartParsingProfile
{
    /// <summary>Detect the model from the name of its input</summary>
    Auto = 0,
    /// <summary>SCHP LIP model: input 'input' (N,3,473,473), BGR, output[1] = fusion logits (N,20,H/4,W/4)</summary>
    SchpLip = 1,
    /// <summary>SegFormer ATR model (mattmdjaga/segformer_b0_clothes): input 'pixel_values' (N,3,S,S), RGB, output 'logits' (N,18,S/4,S/4)</summary>
    SegformerAtr = 2
}

public class PartParsingRunner : ModelRunner
{
#region Variables
    private const string ComputeShaderPath = "Models/SCHP/PartParsing";
    private const int MaxPersonsLimit = 8; // upper bound of the MaxPersons range attribute

    [Tooltip("Which model is used. Auto detects SCHP / SegFormer from the ONNX. Input Width/Height 0 = default size of the model " +
             "(SCHP 473, SegFormer 384; SegFormer sizes must be a multiple of 32, 512 is more accurate but slower).")]
    public PartParsingProfile Profile = PartParsingProfile.Auto;

    [Tooltip("Maximum number of persons that get body parts per frame. Cost grows linearly (batched inference), reduce this on weak hardware.")]
    [Range(1, MaxPersonsLimit)]
    public int MaxPersons = 4;

    [Tooltip("Persons whose bounding box is smaller than this (in output pixels, height) are not parsed - SCHP is unreliable on tiny persons")]
    public int MinPersonHeight = 48;

    [Tooltip("Side length of the square crop relative to the larger bounding box side")]
    [Range(1.0f, 1.5f)]
    public float CropMargin = 1.1f;

    [Tooltip("Takes the majority label of the last three frames for each pixel. Removes flicker at the borders of body parts " +
             "(visible with effects like full opacity) at the cost of one frame of delay for real changes; fast motion can smear " +
             "labels slightly at part borders.")]
    public bool TemporalStabilization = true;

    /// <summary>YOLO instance buffer (int2: object index, class code) with body parts, valid for <see cref="ModelRunner.OutputFrameId"/></summary>
    public ComputeBuffer RefinedBuffer { get; private set; }

    /// <summary>Number of persons parsed in the last run</summary>
    public int LastParsedPersons { get; private set; }

    private YOLOSegmentationRunner yolo;
    private Model loadedModel;
    private PartParsingProfile resolvedProfile = PartParsingProfile.Auto;
    private ComputeBuffer labelMapBuffer;
    private ComputeShader shader;
    private int cropKernel, copyKernel, compositeKernel, voteKernel, clearHistoryKernel;

    // Labels of the last two frames per pixel for the temporal vote; must be cleared whenever frames were not parsed in sequence
    private ComputeBuffer historyBuffer;
    private bool historyDirty = true;

    private ComputeBuffer cropParamsBuffer;
    private ComputeBuffer objectSlotBuffer;

    private readonly Dictionary<int, Tensor<float>> inputTensors = new Dictionary<int, Tensor<float>>();
    private Tensor<int> labelTensor;

    private float[] cropParams;
    private int[] objectSlots;
    private int numSlots;
    private bool warnedMetadata;
#endregion

#region Model Preparation
    /// <summary>The model that is used (<see cref="Profile"/>, or detected from the ONNX if Auto)</summary>
    public PartParsingProfile ResolvedProfile
    {
        get
        {
            if (resolvedProfile != PartParsingProfile.Auto) return resolvedProfile;
            if (Profile != PartParsingProfile.Auto) return resolvedProfile = Profile;
            if (ModelAsset == null) return PartParsingProfile.SchpLip;
            EnsureModelLoaded();
            string input = loadedModel.inputs.Count > 0 ? loadedModel.inputs[0].name : "";
            return resolvedProfile = input == "pixel_values" ? PartParsingProfile.SegformerAtr : PartParsingProfile.SchpLip;
        }
    }

    /// <summary>True if the model can predict this body part (LIP label index, see <see cref="BodyParts"/>)</summary>
    public bool SupportsPart(int lipLabel)
    {
        return lipLabel != BodyParts.Background && Array.IndexOf(LabelMap, lipLabel) >= 0;
    }

    private bool IsSegformer => ResolvedProfile == PartParsingProfile.SegformerAtr;
    // label of the model -> LIP label (the body part IDs used everywhere else)
    private int[] LabelMap => IsSegformer ? BodyParts.AtrToLip : BodyParts.LipToLip;
    private int DefaultInputSize => IsSegformer ? 384 : 473;

    private void EnsureModelLoaded()
    {
        if (loadedModel == null) loadedModel = ModelLoader.Load(ModelAsset);
    }

    protected override void Awake()
    {
        // Optional component: without an ONNX the stage simply stays off (no error), so the prefab can stay in the scene
        if (ModelAsset == null)
        {
            Debug.Log("PartParsing: no ONNX assigned, body part segmentation is off. See Models/SCHP/README.md.", this);
            enabled = false;
            return;
        }
        SyncWithSegmentation();
        base.Awake();
    }

    protected override void OnEnable()
    {
        SyncWithSegmentation();
        base.OnEnable();
    }

    /// <summary>
    /// The refined buffer must have exactly the layout of the YOLO instance buffer, so image and output size are taken from it.
    /// Only the model input size is configured here (0 = default of the model).
    /// </summary>
    private void SyncWithSegmentation()
    {
        if (IsPrepared) return;
        var source = FindAnyObjectByType<YOLOSegmentationRunner>();
        if (source != null)
        {
            ImageWidth = source.ImageWidth;
            ImageHeight = source.ImageHeight;
            OutputWidth = source.OutputWidth;
            OutputHeight = source.OutputHeight;
            MaxObjects = source.MaxObjects;
        }
        if (InputWidth <= 0) InputWidth = DefaultInputSize;
        if (InputHeight <= 0) InputHeight = DefaultInputSize;
    }

    protected override void PrepareModel()
    {
        EnsureModelLoaded();
        var model = loadedModel;
        loadedModel = null;
        bool segformer = IsSegformer;
        var graph = new FunctionalGraph();

        // Preprocessing (colour order, normalisation) is done by PartParsing.compute, the input is already in the format the model expects
        var input = graph.AddInput(DataType.Float, new DynamicTensorShape(-1, 3, InputHeight, InputWidth));
        var outputs = Functional.Forward(model, input);

        // SCHP outputs: [0] parsing logits, [1] fusion logits (final prediction in the SCHP reference code), [2] edge logits
        // (N x 20 x 119 x 119 for a 473 x 473 input). SegFormer has one output: logits (N x 18 x S/4 x S/4)
        var logits = outputs[segformer ? 0 : 1];
        logits = Functional.Interpolate(logits, new int[] { InputHeight, InputWidth }, mode: "linear");
        var labels = Functional.ArgMax(logits, 1); // N x H x W, label of the model per pixel

        runtimeModel = graph.Compile(labels);

        var asset = Resources.Load<ComputeShader>(ComputeShaderPath);
        if (asset == null) throw new InvalidOperationException("Missing compute shader: " + ComputeShaderPath);
        shader = Instantiate(asset); // private bindings
        cropKernel = shader.FindKernel("CropInput");
        copyKernel = shader.FindKernel("CopyInstances");
        compositeKernel = shader.FindKernel("Composite");
        voteKernel = shader.FindKernel("TemporalVote");
        clearHistoryKernel = shader.FindKernel("ClearHistory");

        RefinedBuffer = new ComputeBuffer(OutputWidth * OutputHeight, sizeof(int) * 2);
        historyBuffer = new ComputeBuffer(OutputWidth * OutputHeight, sizeof(uint));
        historyDirty = true;
        cropParamsBuffer = new ComputeBuffer(MaxPersonsLimit, sizeof(float) * 4);
        objectSlotBuffer = new ComputeBuffer(Mathf.Max(1, MaxObjects), sizeof(int));
        cropParams = new float[MaxPersonsLimit * 4];
        objectSlots = new int[Mathf.Max(1, MaxObjects)];

        var map = LabelMap;
        labelMapBuffer = new ComputeBuffer(map.Length, sizeof(int));
        labelMapBuffer.SetData(map);
        if (segformer)
        {
            shader.SetInt("BgrOrder", 0); // RGB, ImageNet normalisation
            shader.SetVector("Mean", new Vector4(0.485f, 0.456f, 0.406f, 0));
            shader.SetVector("Std", new Vector4(0.229f, 0.224f, 0.225f, 1));
        }
        else
        {
            shader.SetInt("BgrOrder", 1); // BGR, the SCHP normalisation (given in BGR order)
            shader.SetVector("Mean", new Vector4(0.406f, 0.456f, 0.485f, 0));
            shader.SetVector("Std", new Vector4(0.225f, 0.224f, 0.229f, 1));
        }
        shader.SetInt("CropSize", InputWidth);
        shader.SetInt("Width", OutputWidth);
        shader.SetInt("Height", OutputHeight);
        shader.SetInt("PersonClass", BodyParts.PersonClassId);
        shader.SetInt("InputIsLinear", QualitySettings.activeColorSpace == ColorSpace.Linear ? 1 : 0);
    }
#endregion

#region Model Execution
    /// <summary>
    /// Adds body parts to the result of the segmentation model for the frame set with <see cref="ModelRunner.SetInputFrame"/>.
    /// The segmentation model must have finished that frame and must have CPU metadata (bounding boxes) enabled.
    /// </summary>
    public IEnumerator RunModel(Texture frame, YOLOSegmentationRunner segmentation)
    {
        yolo = segmentation;
        numSlots = 0;
        bool historyDirtyBefore = historyDirty;
        historyDirty = true; // reset below once this frame is parsed; stays set otherwise, so the next frame starts without stale history
        if (yolo == null || yolo.OutputBuffer == null || yolo.OutputFrameId != InputFrameId) yield break;
        if (!yolo.RequireCpuMetadataReadback)
        {
            if (!warnedMetadata) Debug.LogWarning("PartParsing: the segmentation model must provide CPU metadata (bounding boxes).", this);
            warnedMetadata = true;
            yield break;
        }

        // Start from the plain YOLO result
        shader.SetBuffer(copyKernel, "SnapshotSource", yolo.OutputBuffer);
        shader.SetBuffer(copyKernel, "Segmentation", RefinedBuffer);
        shader.Dispatch(copyKernel, Mathf.CeilToInt(OutputWidth * OutputHeight / 64f), 1, 1);

        var persons = SelectPersons(yolo);
        numSlots = persons.Count;
        LastParsedPersons = numSlots;
        if (numSlots == 0)
        {
            OutputFrameId = InputFrameId; // nothing to refine, the copy is the result
            yield break;
        }

        // The history is only valid for frames parsed in sequence: persons that were absent (or not parsed) in the previous frame start fresh
        if (historyDirtyBefore && TemporalStabilization && historyBuffer != null)
        {
            shader.SetBuffer(clearHistoryKernel, "History", historyBuffer);
            shader.Dispatch(clearHistoryKernel, Mathf.CeilToInt(OutputWidth * OutputHeight / 64f), 1, 1);
        }
        historyDirty = !TemporalStabilization; // history is not maintained while the vote is off

        // Crop the persons out of the frame
        PrepareCrops(persons, frame);
        var input = GetInputTensor(numSlots);
        shader.SetTexture(cropKernel, "Frame", frame);
        shader.SetBuffer(cropKernel, "CropParams", cropParamsBuffer);
        shader.SetBuffer(cropKernel, "InputTensor", ComputeTensorData.Pin(input).buffer);
        int groups = Mathf.CeilToInt(InputWidth / 8f);
        shader.Dispatch(cropKernel, groups, groups, numSlots);

        // Batched inference, ReadOutput writes the result into the refined buffer
        schedule = worker.ScheduleIterable(input);
        yield return RunInference();
    }

    public override IEnumerator RunModel(params Texture[] inputs)
    {
        if (yolo == null) yolo = FindAnyObjectByType<YOLOSegmentationRunner>();
        return RunModel(inputs[0], yolo);
    }

    protected override void PeekOutput()
    {
        labelTensor = worker.PeekOutput(0) as Tensor<int>;
    }

    // The labels are consumed on the GPU only, dependent work can be enqueued right away
    protected override bool RequestsDone() => true;

    protected override void ReadOutput()
    {
        var content = yolo.OutputContentSize;
        int kernel = TemporalStabilization ? voteKernel : compositeKernel;
        shader.SetBuffer(kernel, "Segmentation", RefinedBuffer);
        shader.SetBuffer(kernel, "Labels", ComputeTensorData.Pin(labelTensor).buffer);
        shader.SetBuffer(kernel, "ObjectSlot", objectSlotBuffer);
        shader.SetBuffer(kernel, "LabelMap", labelMapBuffer);
        shader.SetBuffer(kernel, "CropParams", cropParamsBuffer);
        if (TemporalStabilization) shader.SetBuffer(kernel, "History", historyBuffer);
        shader.SetFloat("ContentWidth", content.x);
        shader.SetFloat("ContentHeight", content.y);
        shader.Dispatch(kernel, Mathf.CeilToInt(OutputWidth / 8f), Mathf.CeilToInt(OutputHeight / 8f), 1);
        labelTensor = null; // owned by the worker
    }

    public override void DisposeOutput()
    {
        labelTensor = null;
    }
#endregion

#region Person selection and cropping
    private struct Person
    {
        public int Index;
        public float Area;
    }

    private List<Person> SelectPersons(YOLOSegmentationRunner seg)
    {
        // Bounding boxes are in pixels of the segmentation output (center x, center y, width, height)
        var list = new List<Person>();
        var boxes = seg.BBoxes;
        var labels = seg.LabelIDs;
        for (int i = 0; i < seg.NumObjDetected && i < objectSlots.Length; i++)
        {
            if (labels[i] != BodyParts.PersonClassId) continue;
            float w = boxes[i * 4 + 2];
            float h = boxes[i * 4 + 3];
            if (h < MinPersonHeight) continue;
            list.Add(new Person { Index = i, Area = w * h });
        }
        list.Sort((a, b) => b.Area.CompareTo(a.Area)); // largest (= closest, most reliable) persons first
        int max = Mathf.Min(MaxPersons, MaxPersonsLimit);
        if (list.Count > max) list.RemoveRange(max, list.Count - max);
        return list;
    }

    /// <summary>
    /// Computes one square crop (in top-down UV space of the frame) per person.
    /// The crop is square in PIXELS of the frame, which is what the model expects.
    /// </summary>
    private void PrepareCrops(List<Person> persons, Texture frame)
    {
        var content = yolo.OutputContentSize;
        var boxes = yolo.BBoxes;

        Array.Fill(objectSlots, -1);
        for (int slot = 0; slot < persons.Count; slot++)
        {
            int i = persons[slot].Index;
            // bounding box in UV space of the image
            float cu = boxes[i * 4] / content.x;
            float cv = boxes[i * 4 + 1] / content.y;
            float wu = boxes[i * 4 + 2] / content.x;
            float hv = boxes[i * 4 + 3] / content.y;

            float sidePixels = Mathf.Max(wu * frame.width, hv * frame.height) * CropMargin;
            float du = sidePixels / frame.width;
            float dv = sidePixels / frame.height;

            cropParams[slot * 4] = cu - du * 0.5f;
            cropParams[slot * 4 + 1] = cv - dv * 0.5f;
            cropParams[slot * 4 + 2] = du;
            cropParams[slot * 4 + 3] = dv;
            objectSlots[i] = slot;
        }
        cropParamsBuffer.SetData(cropParams);
        objectSlotBuffer.SetData(objectSlots);
    }

    private Tensor<float> GetInputTensor(int batch)
    {
        if (!inputTensors.TryGetValue(batch, out var tensor))
        {
            tensor = new Tensor<float>(new TensorShape(batch, 3, InputHeight, InputWidth));
            inputTensors[batch] = tensor;
        }
        return tensor;
    }
#endregion

    private void OnDestroy()
    {
        if (worker != null) worker.Dispose();
        foreach (var t in inputTensors.Values) t.Dispose();
        inputTensors.Clear();
        RefinedBuffer?.Release();
        historyBuffer?.Release();
        labelMapBuffer?.Release();
        cropParamsBuffer?.Release();
        objectSlotBuffer?.Release();
        if (shader != null) Destroy(shader);
    }
}
