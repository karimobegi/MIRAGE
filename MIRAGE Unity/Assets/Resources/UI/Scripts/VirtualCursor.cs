using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using System.Collections.Generic;

/// <summary>
/// Virtual Cursor for navigating UI with keyboard/gamepad.
///
/// Mimics the input of mouse cursor
///
/// In a headset (world-space canvas, XR active) the cursor can also follow a controller ray: point at the canvas with a Quest
/// controller, the trigger clicks and drags (sliders, the opacity/blur graph). Keyboard/gamepad keep working.
/// </summary>

[RequireComponent(typeof(RectTransform))]
public class VirtualCursor : MonoBehaviour
{
    public bool WorldSpaceCursor = false;
    public float cursorSpeed = 1000f;
    public Image cursorImage;
    public Color normalColor = Color.white;
    public Color clickedColor = Color.yellow;

    [Tooltip("World-space canvas in a headset: move the cursor with a controller ray, the trigger clicks and drags")]
    public bool UseXRController = true;
    [Tooltip("Longest controller ray in metres")]
    public float MaxRayLength = 5f;
    [Tooltip("Width of the drawn controller ray in metres (0 = not drawn)")]
    public float RayWidth = 0.003f;

    private RectTransform rectTransform;
    private Canvas canvas;
    private PointerEventData pointerEventData;
    private EventSystem eventSystem;
    private bool isDragging = false;
    private GameObject dragHandler = null;

    private GraphicRaycaster raycaster;

    private float scale;
    private bool xrTriggerHeld;
    private LineRenderer rayLine;
    private Vector2 lastScreenPosition;

  
    void Start()
    {
        rectTransform = GetComponent<RectTransform>();
        canvas = GetComponentInParent<Canvas>();
        eventSystem = EventSystem.current;
        pointerEventData = new PointerEventData(eventSystem);
        raycaster = canvas.GetComponent<GraphicRaycaster>();
        scale = canvas.GetComponent<RectTransform>().localScale.x;

        // Center cursor initially
        //rectTransform.position = new Vector2(Screen.width / 2f, Screen.height / 2f);
        
        // Hide system cursor
      //  Cursor.visible = false;
       // Cursor.lockState = CursorLockMode.Locked;
    }

    void Update()
    {
        RectTransform canvasRect = canvas.GetComponent<RectTransform>();
        scale = canvasRect.localScale.x; // changes when the canvas switches between screen and world space
        Ray ray = default;
        var hand = UnityEngine.XR.XRNode.RightHand;
        bool controller = UseXRController && WorldSpaceCursor && XRControllerInput.IsXRActive &&
                          XRControllerInput.TryGetRay(out ray, out hand);
        bool xrTrigger = false;
        if (controller)
        {
            xrTrigger = XRControllerInput.Trigger(hand);
            // The cursor follows the point where the controller ray meets the canvas
            var plane = new Plane(canvasRect.forward, canvasRect.position);
            float length = MaxRayLength;
            if (plane.Raycast(ray, out float distance) && distance <= MaxRayLength)
            {
                rectTransform.position = ray.GetPoint(distance);
                length = distance;
            }
            DrawRay(ray.origin, ray.GetPoint(length));
        }
        else
        {
            if (rayLine != null) rayLine.enabled = false;
            // Move cursor along the canvas (also when the canvas is turned towards a headset user)
            Vector2 movement = new Vector2(
                Input.GetAxis("Horizontal") * cursorSpeed * Time.deltaTime * scale,
                Input.GetAxis("Vertical") * cursorSpeed * Time.deltaTime * scale
            );
            rectTransform.position += canvasRect.right * movement.x + canvasRect.up * movement.y;
        }

        // Clamp to the canvas rectangle, in the canvas' own plane
        Vector3 local = canvasRect.InverseTransformPoint(rectTransform.position);
        Rect bounds = canvasRect.rect;
        local.x = Mathf.Clamp(local.x, bounds.xMin, bounds.xMax);
        local.y = Mathf.Clamp(local.y, bounds.yMin, bounds.yMax);
        local.z = 0f;
        rectTransform.position = canvasRect.TransformPoint(local);

        // Update pointer position and process hover/drag
        if(WorldSpaceCursor) {
            pointerEventData.position = Camera.main.WorldToScreenPoint(transform.position);

        } else {
            pointerEventData.position = rectTransform.position;
        }

        pointerEventData.delta = pointerEventData.position - lastScreenPosition; // Add delta for drag events
        lastScreenPosition = pointerEventData.position;
        ProcessHover();

        if (isDragging && dragHandler != null)
        {
            ExecuteEvents.Execute(dragHandler, pointerEventData, ExecuteEvents.dragHandler);
        }

        // Handle clicking (Submit, or the controller trigger)
        bool pressed = Input.GetButtonDown("Submit") || (xrTrigger && !xrTriggerHeld);
        bool released = Input.GetButtonUp("Submit") || (!xrTrigger && xrTriggerHeld);
        xrTriggerHeld = xrTrigger;
        if (pressed)
        {
            HandlePress();
            cursorImage.color = clickedColor;
        }
        else if (released)
        {
            HandleRelease();
            cursorImage.color = normalColor;
        }
    }

    private void DrawRay(Vector3 from, Vector3 to)
    {
        if (RayWidth <= 0f) return;
        if (rayLine == null)
        {
            var go = new GameObject("Controller Ray");
            rayLine = go.AddComponent<LineRenderer>();
            rayLine.useWorldSpace = true;
            rayLine.positionCount = 2;
            rayLine.widthMultiplier = RayWidth;
            rayLine.material = new Material(Shader.Find("Sprites/Default"));
            rayLine.startColor = new Color(1f, 1f, 1f, 0.8f);
            rayLine.endColor = new Color(1f, 1f, 1f, 0.2f);
        }
        rayLine.enabled = true;
        rayLine.SetPosition(0, from);
        rayLine.SetPosition(1, to);
    }

    private void ProcessHover()
    {
        List<RaycastResult> results = new List<RaycastResult>();
        EventSystem.current.RaycastAll(pointerEventData, results);

        if (results.Count > 0)
        {
            GameObject currentObject = results[0].gameObject;

            // Handle enter/exit events
            if (pointerEventData.pointerEnter != currentObject)
            {
                if (pointerEventData.pointerEnter != null)
                    ExecuteEvents.Execute(pointerEventData.pointerEnter, pointerEventData, ExecuteEvents.pointerExitHandler);

                GameObject newEnterTarget = ExecuteEvents.ExecuteHierarchy(currentObject, pointerEventData, ExecuteEvents.pointerEnterHandler);
                pointerEventData.pointerEnter = newEnterTarget ?? currentObject;
            }
        }
        else if (pointerEventData.pointerEnter != null)
        {
            ExecuteEvents.Execute(pointerEventData.pointerEnter, pointerEventData, ExecuteEvents.pointerExitHandler);
            pointerEventData.pointerEnter = null;
        }
    }

    private void HandlePress()
    {
        List<RaycastResult> results = new List<RaycastResult>();
        //EventSystem.current.RaycastAll(pointerEventData, results);
        raycaster.Raycast(pointerEventData, results);

        if (results.Count > 0)
        {
            GameObject hitObject = results[0].gameObject;
            pointerEventData.pressPosition = pointerEventData.position;
            pointerEventData.pointerPressRaycast = results[0];
            
            GameObject newPointerPress = ExecuteEvents.ExecuteHierarchy(hitObject, pointerEventData, ExecuteEvents.pointerDownHandler);
            if (newPointerPress == null)
                newPointerPress = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hitObject);
            
            pointerEventData.pointerPress = newPointerPress;
            pointerEventData.rawPointerPress = hitObject;

            // Check for drag handler
            dragHandler = ExecuteEvents.GetEventHandler<IDragHandler>(hitObject);
            if (dragHandler != null)
            {
                isDragging = true;
                ExecuteEvents.Execute(dragHandler, pointerEventData, ExecuteEvents.beginDragHandler);
                pointerEventData.dragging = true;
            }
        }
    }

    private void HandleRelease()
    {
        if (isDragging && dragHandler != null)
        {
            ExecuteEvents.Execute(dragHandler, pointerEventData, ExecuteEvents.endDragHandler);
            pointerEventData.dragging = false;
            isDragging = false;
            dragHandler = null;
        }

        GameObject pointerUpHandler = ExecuteEvents.GetEventHandler<IPointerUpHandler>(pointerEventData.pointerPress);
        if (pointerUpHandler != null)
            ExecuteEvents.Execute(pointerUpHandler, pointerEventData, ExecuteEvents.pointerUpHandler);

        GameObject pointerClickHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(pointerEventData.pointerPress);
        if (pointerClickHandler != null && pointerEventData.pointerPress == pointerClickHandler)
            ExecuteEvents.Execute(pointerClickHandler, pointerEventData, ExecuteEvents.pointerClickHandler);

        pointerEventData.pressPosition = Vector2.zero;
        pointerEventData.pointerPress = null;
        pointerEventData.rawPointerPress = null;
    }

    void OnDisable()
    {
        // Restore system cursor
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
        if (rayLine != null) rayLine.enabled = false;
        // A release while hidden would be lost: end an open press/drag now
        if (pointerEventData != null && (xrTriggerHeld || isDragging)) HandleRelease();
        xrTriggerHeld = false;
    }

    void OnDestroy()
    {
        if (rayLine != null) Destroy(rayLine.gameObject);
    }

    public void ToggleCursor(bool state)
    {
        transform.position = transform.parent.position;
        gameObject.SetActive(state);
    }
}
