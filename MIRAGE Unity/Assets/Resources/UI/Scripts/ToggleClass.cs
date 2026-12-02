using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class ToggleClass : MonoBehaviour
{
    public ClassSetting ClassSetting;
    public TMP_Text text;

    /// <summary>
    /// If true, this toggle does not select a class but switches the page of the class list (objects / body parts)
    /// </summary>
    [NonSerialized] public bool IsPageSwitch;
    [NonSerialized] public Action<bool> OnPageSwitch;

    public void OnToggle(bool value) {
        if (IsPageSwitch) {
            OnPageSwitch?.Invoke(value);
            return;
        }
        if (PipelineUIHandler.Instance != null) PipelineUIHandler.Instance.ToggleClass(value, ClassSetting);
    }

    public void SetSelectedWithoutNotify(bool value)
    {
        var toggle = GetComponent<Toggle>();
        if (toggle == null) toggle = GetComponentInChildren<Toggle>(true);
        if (toggle != null) toggle.SetIsOnWithoutNotify(value);
    }
}
