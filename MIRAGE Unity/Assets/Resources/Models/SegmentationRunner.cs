using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System.Linq;
using Unity.InferenceEngine;


/// <summary>
/// Abstract class for Segmentation Models, e.g. YOLO
/// </summary>
public abstract class SegmentationRunner : ModelRunner
{

    /// <summary>
    /// TextAsset containing the class names
    /// </summary>
    public TextAsset TextAsset;

    public abstract int NumObjDetected {get;}

    /// <summary>
    /// The output buffer for Segmentation Models in this pipeline
    /// is in the shape of <int2>
    /// 
    /// Each int2 contains the mask index and Class ID
    /// The Mask index describes an individual object, the Class ID is used to identify the class of the object
    /// 
    /// E.g.
    /// Mask: 0, Class: 1 -> Object 0 of Class 1
    /// Mask: 1, Class: 2 -> Object 1 of Class 2
    /// Mask: 2, Class 1 -> Object 2 of Class 1
    /// 
    /// This allows us to apply different post-processing effects to individual objects of the same class
    /// </summary>
    public ComputeBuffer OutputBuffer;

    private PartParsingRunner partParsing;
    private PoseRunner pose;

    /// <summary>
    /// Registers the optional body part parsing stage that refines the output of this model
    /// </summary>
    public void AttachPartParsing(PartParsingRunner runner)
    {
        partParsing = runner;
    }

    /// <summary>
    /// Registers the optional pose stage that provides the bone-gradient DR field for the persons of this model
    /// </summary>
    public void AttachPose(PoseRunner runner)
    {
        pose = runner;
    }

    /// <summary>The prepared pose stage, null if the scene has none</summary>
    public PoseRunner BoneDrSource => pose != null && pose.enabled && pose.IsPrepared ? pose : null;

    /// <summary>
    /// Bone-gradient DR per pixel of <see cref="OutputBuffer"/> (see <see cref="PoseRunner.FieldBuffer"/>), null without a pose stage.
    /// The pipeline computes it for every frame while bones have DR, so it belongs to the same frame as the segmentation.
    /// </summary>
    public ComputeBuffer BoneDrField => BoneDrSource != null ? pose.FieldBuffer : null;

    /// <summary>
    /// The buffer that effects should read. This is <see cref="OutputBuffer"/>, unless body part parsing produced a result
    /// for the same frame. Then it is the same buffer with the class codes of person pixels refined to body parts
    /// (see <see cref="BodyParts"/>). Object indices are identical in both buffers.
    /// </summary>
    public ComputeBuffer ActiveOutputBuffer
    {
        get
        {
            if (partParsing != null && partParsing.enabled && partParsing.IsEnabled && partParsing.IsPrepared &&
                partParsing.RefinedBuffer != null && OutputFrameId >= 0 && partParsing.OutputFrameId == OutputFrameId)
                return partParsing.RefinedBuffer;
            return OutputBuffer;
        }
    }

}