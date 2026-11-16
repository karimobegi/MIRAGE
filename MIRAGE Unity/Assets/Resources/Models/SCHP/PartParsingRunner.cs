using System;
using System.Collections;
using System.Collections.Generic;
using Unity.InferenceEngine;
using UnityEngine;

/// <summary>
/// Human body part parsing with SCHP (Self-Correction-Human-Parsing, LIP dataset, 20 labels)
/// https://github.com/GoGoDuck912/Self-Correction-Human-Parsing
///
/// This is an OPTIONAL stage that refines the output of the <see cref="YOLOSegmentationRunner"/>: every pixel YOLO assigned to a person
/// is additionally labelled with a body part (face, hair, upper clothes, arms, ...). See <see cref="BodyParts"/> for the encoding.
/// All existing effects keep working, they just read <see cref="SegmentationRunner.ActiveOutputBuffer"/>.
///
/// Setup (same as for YOLO, MI-GAN and Depth): add the PartParsing prefab to the scene (e.g. below the "Models" object)
/// and assign the SCHP ONNX (LIP model, 473x473 input) to its Model Asset field. See Models/SCHP/README.md.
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
public class PartParsingRunner : ModelRunner
{
#region Variables
    private const string ComputeShaderPath = "Models/SCHP/PartParsing";
    private const int MaxPersonsLimit = 8; // upper bound of the MaxPersons range attribute
    private const int DefaultInputSize = 473; // SCHP LIP input size

    [Tooltip("Maximum number of persons that get body parts per frame. Cost grows linearly (batched inference), reduce this on weak hardware.")]
    [Range(1, MaxPersonsLimit)]
    public int MaxPersons = 4;

    [Tooltip("Persons whose bounding box is smaller than this (in output pixels, height) are not parsed - SCHP is unreliable on tiny persons")]
    public int MinPersonHeight = 48;

    [Tooltip("Side length of the square crop relative to the larger bounding box side")]
    [Range(1.0f, 1.5f)]
    public float CropMargin = 1.1f;

    /// <summary>YOLO instance buffer (int2: object index, class code) with body parts, valid for <see cref="ModelRunner.OutputFrameId"/></summary>
    public ComputeBuffer RefinedBuffer { get; private set; }

    /// <summary>Number of persons parsed in the last run</summary>
    public int LastParsedPersons { get; private set; }

    private YOLOSegmentationRunner yolo;
    private ComputeShader shader;
    private int cropKernel, copyKernel, compositeKernel;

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
    /// Only the model input size (473 for the LIP model) is configured here.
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
        var model = ModelLoader.Load(ModelAsset);
        var graph = new FunctionalGraph();

        // Preprocessing (BGR, normalisation) is done by PartParsing.compute, the input is already in the format the model expects
        var input = graph.AddInput(DataType.Float, new DynamicTensorShape(-1, 3, InputHeight, InputWidth));
        var outputs = Functional.Forward(model, input);

        // SCHP outputs: [0] parsing logits, [1] fusion logits (final prediction in the SCHP reference code), [2] edge logits
        // All logits are 20 x 119 x 119 for a 473 x 473 input
        var logits = outputs[1];
        logits = Functional.Interpolate(logits, new int[] { InputHeight, InputWidth }, mode: "linear");
        var labels = Functional.ArgMax(logits, 1); // N x H x W, LIP label per pixel

        runtimeModel = graph.Compile(labels);

        var asset = Resources.Load<ComputeShader>(ComputeShaderPath);
        if (asset == null) throw new InvalidOperationException("Missing compute shader: " + ComputeShaderPath);
        shader = Instantiate(asset); // private bindings
        cropKernel = shader.FindKernel("CropInput");
        copyKernel = shader.FindKernel("CopyInstances");
        compositeKernel = shader.FindKernel("Composite");

        RefinedBuffer = new ComputeBuffer(OutputWidth * OutputHeight, sizeof(int) * 2);
        cropParamsBuffer = new ComputeBuffer(MaxPersonsLimit, sizeof(float) * 4);
        objectSlotBuffer = new ComputeBuffer(Mathf.Max(1, MaxObjects), sizeof(int));
        cropParams = new float[MaxPersonsLimit * 4];
        objectSlots = new int[Mathf.Max(1, MaxObjects)];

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
        shader.SetBuffer(compositeKernel, "Segmentation", RefinedBuffer);
        shader.SetBuffer(compositeKernel, "Labels", ComputeTensorData.Pin(labelTensor).buffer);
        shader.SetBuffer(compositeKernel, "ObjectSlot", objectSlotBuffer);
        shader.SetBuffer(compositeKernel, "CropParams", cropParamsBuffer);
        shader.SetFloat("ContentWidth", content.x);
        shader.SetFloat("ContentHeight", content.y);
        shader.Dispatch(compositeKernel, Mathf.CeilToInt(OutputWidth / 8f), Mathf.CeilToInt(OutputHeight / 8f), 1);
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
        cropParamsBuffer?.Release();
        objectSlotBuffer?.Release();
        if (shader != null) Destroy(shader);
    }
}
