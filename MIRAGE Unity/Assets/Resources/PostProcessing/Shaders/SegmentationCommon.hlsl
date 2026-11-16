#ifndef SEGMENTATION_COMMON_INCLUDED
#define SEGMENTATION_COMMON_INCLUDED

struct ClassSettings {
    int classId;
    float minRange;
    float maxRange;
    float4 color;
};

StructuredBuffer<ClassSettings> selectedClasses;
int selectedClassesCount;
int _UseDepthFilter;
int _DepthObjectCapacity;
StructuredBuffer<float> objectDepths;

float ReadObjectDepth(int objectId)
{
    float value = -1.0;
    [branch] if (objectId >= 0 && objectId < _DepthObjectCapacity) value = objectDepths[objectId];
    return value;
}

bool IsDepthInRange(float depth, float minimum, float maximum)
{
    return _UseDepthFilter == 0 || (isfinite(depth) && depth > 0 && depth >= minimum && depth <= maximum);
}

// Class codes: plain YOLO class IDs (< PART_BASE) or body parts of a person: part * PART_BASE + classId (see BodyParts.cs)
// A setting with a plain class ID matches the whole class including its body parts,
// a setting with a body part ID only matches exactly that body part.
#define PART_BASE 1000

// YOLO class of a class code (-1 for background, which never matches a setting)
int BaseClassOf(int classCode)
{
    return classCode < 0 ? -1 : (int)((uint)classCode % (uint)PART_BASE);
}

bool ClassMatches(int settingId, int pixelCode)
{
    return settingId >= PART_BASE ? settingId == pixelCode : settingId == BaseClassOf(pixelCode);
}

bool IsClassSelected(int classIndex)
{
    for (int i = 0; i < selectedClassesCount; i++)
    {
        if (ClassMatches(selectedClasses[i].classId, classIndex))
            return true;
    }
    return false;
}

bool IsClassSelected(int classId, float depth)
{
    for (int i = 0; i < selectedClassesCount; i++)
    {
        if (ClassMatches(selectedClasses[i].classId, classId))
        {
            if (IsDepthInRange(depth, selectedClasses[i].minRange, selectedClasses[i].maxRange))
            {
                return true;
            }
        }
    }
    return false;
}

float4 GetColorForClassAndDepth(int classId, float depth)
{
    float4 result = float4(0, 0, 0, 0);
    bool found = false;

    // Body part settings are more specific than whole class settings, so they take precedence (first pass).
    // Without body part codes this behaves exactly like before.
    if (classId >= PART_BASE)
    {
        for (int i = 0; i < selectedClassesCount && !found; i++)
        {
            if (selectedClasses[i].classId == classId &&
                IsDepthInRange(depth, selectedClasses[i].minRange, selectedClasses[i].maxRange))
            {
                result = selectedClasses[i].color;
                found = true;
            }
        }
    }

    int baseClass = BaseClassOf(classId);
    for (int j = 0; j < selectedClassesCount && !found; j++)
    {
        if (selectedClasses[j].classId < PART_BASE && selectedClasses[j].classId == baseClass &&
            IsDepthInRange(depth, selectedClasses[j].minRange, selectedClasses[j].maxRange))
        {
            result = selectedClasses[j].color;
            found = true;
        }
    }
    return result;
}

#endif
