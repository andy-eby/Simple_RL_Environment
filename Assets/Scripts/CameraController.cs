using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Attach to the main camera.
/// Controls:
///   Tab           – cycle forward through active chicks
///   Shift+Tab     – cycle backward through active chicks
///   H             – follow the Mother Hen
///   F             – follow the Fox / Predator
///   O             – return to overhead / overview camera
/// </summary>
public class CameraController : MonoBehaviour
{
    [Header("Scene References")]
    [Tooltip("Drag the MotherHen GameObject here.")]
    public Transform motherHen;
    [Tooltip("Drag the PredatorController (Fox) GameObject here.")]
    public Transform predator;

    [Header("Follow Settings")]
    [Tooltip("Height above the target when in follow mode.")]
    public float followHeight = 6f;
    [Tooltip("Distance behind the target when in follow mode.")]
    public float followDistance = 8f;
    [Tooltip("Camera smoothing (lower = smoother).")]
    public float smoothSpeed = 8f;

    [Header("Overhead Settings")]
    [Tooltip("Position used when the Overview mode is active.")]
    public Vector3 overheadPosition = new Vector3(0f, 30f, 0f);
    public Vector3 overheadRotation = new Vector3(90f, 0f, 0f);

    [Header("UI")]
    public GUIStyle labelStyle;

    // ── internal state ────────────────────────────────────────────────────
    private enum Mode { Overhead, Chick, Hen, Fox }
    private Mode currentMode = Mode.Overhead;

    private int chickIndex = 0;          // index into ChickAgent.ActiveChicks
    private Transform followTarget;      // current active follow target

    private Vector3 targetPos;
    private Quaternion targetRot;

    // ─────────────────────────────────────────────────────────────────────

    void Start()
    {
        // Default: overhead
        ApplyOverhead();
    }

    void Update()
    {
        HandleInput();
        RefreshFollowTarget();
    }

    void LateUpdate()
    {
        if (currentMode == Mode.Overhead)
        {
            transform.position = Vector3.Lerp(transform.position, targetPos, smoothSpeed * Time.deltaTime);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, smoothSpeed * Time.deltaTime);
        }
        else if (followTarget != null)
        {
            // Chase cam: offset behind + above the target's facing direction
            Vector3 desiredPos = followTarget.position
                                 - followTarget.forward * followDistance
                                 + Vector3.up * followHeight;
            transform.position = Vector3.Lerp(transform.position, desiredPos, smoothSpeed * Time.deltaTime);

            Quaternion lookRot = Quaternion.LookRotation(followTarget.position - transform.position);
            transform.rotation = Quaternion.Slerp(transform.rotation, lookRot, smoothSpeed * Time.deltaTime);
        }
    }

    // ── Input ─────────────────────────────────────────────────────────────

    void HandleInput()
    {
        var kb = Keyboard.current;
        if (kb == null) return;

        bool shift = kb.shiftKey.isPressed;

        // Cycle chicks
        if (kb.tabKey.wasPressedThisFrame)
        {
            if (shift) CycleChick(-1); else CycleChick(1);
        }

        // Switch to Hen
        if (kb.hKey.wasPressedThisFrame) SwitchToHen();

        // Switch to Fox
        if (kb.fKey.wasPressedThisFrame) SwitchToFox();

        // Switch to Overhead
        if (kb.oKey.wasPressedThisFrame) ApplyOverhead();

    }

    // ── Mode switching ────────────────────────────────────────────────────

    void CycleChick(int direction)
    {
        var chicks = ChickAgent.ActiveChicks;
        if (chicks == null || chicks.Count == 0) return;

        chickIndex = (chickIndex + direction + chicks.Count) % chicks.Count;
        followTarget = chicks[chickIndex]?.transform;
        currentMode = Mode.Chick;
        ChickAgent.CurrentlyViewedChick = chicks[chickIndex];
    }

    void SwitchToHen()
    {
        if (motherHen == null) return;
        followTarget = motherHen;
        currentMode = Mode.Hen;
        ChickAgent.CurrentlyViewedChick = null;
    }

    void SwitchToFox()
    {
        if (predator == null || !predator.gameObject.activeInHierarchy)
        {
            ApplyOverhead();
            return;
        }
        followTarget = predator;
        currentMode = Mode.Fox;
        ChickAgent.CurrentlyViewedChick = null;
    }

    void ApplyOverhead()
    {
        targetPos = overheadPosition;
        targetRot = Quaternion.Euler(overheadRotation);
        followTarget = null;
        currentMode = Mode.Overhead;
        ChickAgent.CurrentlyViewedChick = null;
    }

    /// <summary>
    /// If we're tracking a chick that has been deactivated, jump to the
    /// next available one automatically so the camera never goes orphaned.
    /// </summary>
    void RefreshFollowTarget()
    {
        if (currentMode != Mode.Chick) return;

        var chicks = ChickAgent.ActiveChicks;
        if (chicks == null || chicks.Count == 0)
        {
            ApplyOverhead();
            return;
        }

        // If current follow target is gone, update to a valid one
        if (followTarget == null || !followTarget.gameObject.activeInHierarchy)
        {
            chickIndex = Mathf.Clamp(chickIndex, 0, chicks.Count - 1);
            followTarget = chicks[chickIndex]?.transform;
            ChickAgent.CurrentlyViewedChick = chicks[chickIndex];
        }
    }

    // ── On-screen label ───────────────────────────────────────────────────

    // Cached 1×1 texture used to draw semi-transparent backgrounds
    private Texture2D _bgTex;

    Texture2D GetBgTex()
    {
        if (_bgTex == null)
        {
            _bgTex = new Texture2D(1, 1);
            _bgTex.SetPixel(0, 0, new Color(1f, 1f, 1f, 0.45f));
            _bgTex.Apply();
        }
        return _bgTex;
    }

    void OnGUI()
    {
        string camLabel = GetCameraLabel();
        string foxLabel = GetFoxLabel();

        GUIStyle style = labelStyle ?? GUI.skin.label;

        float padding   = 6f;
        float rowHeight = 22f;
        float labelW    = 420f;

        // ── Top-right HUD: one unified background sized to its content ──
        // Always has the camera row + fox row; width is determined by the
        // camera label (which grows/shrinks with the fox hint).
        float hudX = Screen.width - labelW - 10f;
        float hudY = 10f;
        int   hudRows = 2;
        Rect  hudBg = new Rect(hudX - padding, hudY - padding,
                               labelW + padding * 2, hudRows * rowHeight + padding * 2);
        GUI.color = Color.white;
        GUI.DrawTexture(hudBg, GetBgTex());

        GUI.color = Color.black;
        GUI.Label(new Rect(hudX, hudY, labelW, rowHeight), camLabel, style);
        GUI.Label(new Rect(hudX, hudY + rowHeight,  labelW, rowHeight), foxLabel, style);

        // ── Chick stats panel ──
        if (currentMode == Mode.Chick)
            DrawChickStatsPanel(style, rowHeight, padding);
    }

    void DrawChickStatsPanel(GUIStyle style, float rowHeight, float padding)
    {
        var chicks = ChickAgent.ActiveChicks;
        if (chicks == null || chicks.Count == 0) return;

        ChickAgent chick = ChickAgent.CurrentlyViewedChick;
        if (chick == null || !chick.gameObject.activeInHierarchy)
        {
            // Fallback to the indexed chick if the current viewed chick is not set
            chickIndex = Mathf.Clamp(chickIndex, 0, chicks.Count - 1);
            chick = chicks[chickIndex];
        }
        if (chick == null) return;

        // Determine the display index so the header matches the camera label
        var chicksList = ChickAgent.ActiveChicks;
        int total = chicksList?.Count ?? 0;
        int displayIndex = chickIndex;
        if (ChickAgent.CurrentlyViewedChick != null && chicksList != null)
        {
            int idx = chicksList.IndexOf(ChickAgent.CurrentlyViewedChick);
            if (idx >= 0) displayIndex = idx;
        }

        var lines = new string[]
        {
            $"── Chick {displayIndex + 1} Stats ──",
            $"Cumulative Reward : {chick.GetCumulativeReward():F3}",
            $"Episode Step      : {chick.StepCount} / {chick.MaxStep}",
            $"Time Near Mother  : {chick.timeNearMother}",
            $"Food Collected    : {chick.foodCollected}",
        };

        float panelWidth  = 260f;
        float panelHeight = lines.Length * rowHeight;
        float x = 10f;
        float y = Screen.height - panelHeight - padding * 2 - 10f;

        // Background sized exactly to the content
        Rect bg = new Rect(x - padding, y - padding,
                           panelWidth + padding * 2, panelHeight + padding * 2);
        GUI.color = Color.white;
        GUI.DrawTexture(bg, GetBgTex());

        for (int i = 0; i < lines.Length; i++)
        {
            GUI.color = Color.black;
            GUI.Label(new Rect(x, y + i * rowHeight, panelWidth, rowHeight), lines[i], style);
        }
    }

    string GetCameraLabel()
    {
        bool foxActive = predator != null && predator.gameObject.activeInHierarchy;
        string foxHint = foxActive ? "  [F]=Fox" : "";

        switch (currentMode)
        {
            case Mode.Overhead:
                return $"Camera: Overview  [Tab]=Chick  [H]=Hen{foxHint}";
            case Mode.Hen:
                return $"Camera: Mother Hen  [Tab]=Chick{foxHint}  [O]=Overview";
            case Mode.Fox:
                return "Camera: Fox / Predator  [Tab]=Chick  [H]=Hen  [O]=Overview";
            case Mode.Chick:
                var chicksList = ChickAgent.ActiveChicks;
                int total = chicksList?.Count ?? 0;
                int displayIndex = chickIndex;
                if (ChickAgent.CurrentlyViewedChick != null && chicksList != null)
                {
                    int idx = chicksList.IndexOf(ChickAgent.CurrentlyViewedChick);
                    if (idx >= 0) displayIndex = idx;
                }
                return $"Camera: Chick {displayIndex + 1} / {total}  [Tab/Shift+Tab]=Cycle  [H]=Hen{foxHint}  [O]=Overview";
            default:
                return string.Empty;
        }
    }

    string GetFoxLabel()
    {
        bool foxActive = predator != null && predator.gameObject.activeInHierarchy;
        string state = foxActive ? "ACTIVE" : "WAITING";
        return $"Fox: {state}";
    }
}
