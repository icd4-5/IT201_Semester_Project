using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

// Controls the entrance -> game room -> spawn loop.
// Link WhackAMoleInteract.onGameStarted to StartGame() in the Inspector.
public class WhackAMoleSession : MonoBehaviour
{
    [Header("Player and spawn locations")]
    public Transform player;
    public Camera playerCamera;
    public Transform gameSpawnPoint;
    public Transform returnSpawnPoint;

    [Header("Connected components")]
    public WhackAMoleInteract entranceInteraction;
    public WhackAMoleGame moleGame;
    [Tooltip("Optional. If empty, finds FirstPersonWalker on Player automatically.")]
    public MonoBehaviour playerMovementScript;

    [Header("Timing")]
    [Min(1)] public int countdownSeconds = 5;
    [Range(15f, 60f)] public float roundDuration = 45f;
    [Min(0f)] public float resultsSeconds = 2f;
    [Min(1)] public int pointsPerHit = 10;

    [Header("Local high score (no wall sign)")]
    public string highScoreKey = "IT201_WhackAMole_HighScore";
    public float mouseSensitivity = 0.12f;

    private enum Phase { Idle, Settings, Countdown, Playing, Results }
    private Phase phase = Phase.Idle;
    private CharacterController controller;
    private bool previousMovementEnabled;
    private bool previousInteractionEnabled;
    private Quaternion originalCameraLocalRotation;
    private Vector3 fallbackReturnPosition;
    private Quaternion fallbackReturnRotation;
    private float pitch;
    private float secondsLeft;
    private int countdownNumber;
    private int score;
    private int highScore;
    private bool newRecord;
    private Coroutine sequence;
    private int difficulty = 1;
    private bool multiMoleMode;
    private bool difficultyOpen;
    private readonly string[] difficultyNames = { "Easy", "Medium", "Hard" };

    public int Score => score;
    public int HighScore => highScore;
    public bool RoundIsRunning => phase == Phase.Playing;

    private void Awake()
    {
        highScore = PlayerPrefs.GetInt(highScoreKey, 0);
    }

    // Public method appears in the existing Hold-E script's UnityEvent dropdown.
    public void StartGame()
    {
        if (phase != Phase.Idle)
            return;

        if (player == null || playerCamera == null || gameSpawnPoint == null || moleGame == null)
        {
            Debug.LogError("WhackAMoleSession: Assign Player, Player Camera, Game Spawn Point, and Mole Game.", this);
            ResetEntrance();
            return;
        }

        if (!moleGame.IsConfigured())
        {
            Debug.LogError("WhackAMoleSession: Assign a Mole Prefab and at least one Hole Point on WhackAMoleGame.", moleGame);
            ResetEntrance();
            return;
        }

        if (playerMovementScript == null)
            playerMovementScript = player.GetComponent("FirstPersonWalker") as MonoBehaviour;

        if (playerMovementScript == null)
        {
            Debug.LogError("WhackAMoleSession: Can't find FirstPersonWalker. Drag the movement script into Player Movement Script.", this);
            ResetEntrance();
            return;
        }

        controller = player.GetComponent<CharacterController>();
        previousMovementEnabled = playerMovementScript.enabled;
        previousInteractionEnabled = entranceInteraction != null && entranceInteraction.enabled;
        originalCameraLocalRotation = playerCamera.transform.localRotation;
        fallbackReturnPosition = player.position;
        fallbackReturnRotation = player.rotation;
        score = 0;
        secondsLeft = roundDuration;
        newRecord = false;

        // Turning off the walker stops WASD, sprint, gravity, and jumping.
        // We provide mouse look ourselves during countdown and gameplay.
        playerMovementScript.enabled = false;
        if (entranceInteraction != null)
            entranceInteraction.enabled = false;

        // Hold E now opens the menu instead of starting the timer.
        phase = Phase.Settings;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        multiMoleMode = moleGame.multiMoleMode;
        difficultyOpen = false;
    }

    // Apply all three gameplay settings before starting the countdown.
    private void StartConfiguredRound()
    {
        if (phase != Phase.Settings) return;
        roundDuration = Mathf.Clamp(roundDuration, 15f, 60f);
        moleGame.SetDifficulty(difficulty);
        moleGame.SetMultiMoleMode(multiMoleMode);
        TeleportPlayer(gameSpawnPoint.position, gameSpawnPoint.rotation);
        pitch = 0f;
        playerCamera.transform.localRotation = Quaternion.identity;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        phase = Phase.Countdown;
        sequence = StartCoroutine(CountdownAndRound());
    }

    private IEnumerator CountdownAndRound()
    {
        // 5, 4, 3, 2, 1 shown in the center of the Game view.
        for (int number = Mathf.Max(1, countdownSeconds); number >= 1; number--)
        {
            countdownNumber = number;
            yield return new WaitForSeconds(1f);
        }

        phase = Phase.Playing;
        moleGame.BeginRound(this, playerCamera);
        secondsLeft = roundDuration;

        while (phase == Phase.Playing && secondsLeft > 0f)
        {
            secondsLeft -= Time.deltaTime;
            yield return null;
        }

        if (phase == Phase.Playing)
            FinishRound();
    }

    // Called by WhackAMoleGame when the player successfully hits a mole.
    public void RegisterHit()
    {
        if (phase == Phase.Playing)
            score += Mathf.Max(1, pointsPerHit);
    }

    public void FinishRound()
    {
        if (phase != Phase.Playing)
            return;

        phase = Phase.Results;
        secondsLeft = 0f;
        moleGame.EndRound();
        newRecord = score > highScore;
        if (newRecord)
        {
            highScore = score;
            PlayerPrefs.SetInt(highScoreKey, highScore);
            PlayerPrefs.Save();
        }

        if (sequence != null)
            StopCoroutine(sequence);
        sequence = StartCoroutine(ShowResultsAndReturn());
    }

    private IEnumerator ShowResultsAndReturn()
    {
        if (resultsSeconds > 0f)
            yield return new WaitForSeconds(resultsSeconds);

        Vector3 destination = returnSpawnPoint != null ? returnSpawnPoint.position : fallbackReturnPosition;
        Quaternion direction = returnSpawnPoint != null ? returnSpawnPoint.rotation : fallbackReturnRotation;
        TeleportPlayer(destination, direction);
        playerCamera.transform.localRotation = originalCameraLocalRotation;
        if (playerMovementScript != null)
            playerMovementScript.enabled = previousMovementEnabled;

        phase = Phase.Idle;
        sequence = null;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        if (entranceInteraction != null)
        {
            entranceInteraction.ResetInteraction();
            entranceInteraction.enabled = previousInteractionEnabled;
        }
    }

    private void TeleportPlayer(Vector3 position, Quaternion rotation)
    {
        bool wasEnabled = controller != null && controller.enabled;
        if (wasEnabled) controller.enabled = false;
        player.SetPositionAndRotation(position, Quaternion.Euler(0f, rotation.eulerAngles.y, 0f));
        if (wasEnabled) controller.enabled = true;
    }

    private void Update()
    {
        if (phase == Phase.Idle || phase == Phase.Settings || player == null || playerCamera == null)
            return;

        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        if (Cursor.lockState != CursorLockMode.Locked)
        {
            // Click once to recapture mouse; this click won't hit a mole.
            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
            return;
        }

        if (Mouse.current != null)
        {
            Vector2 delta = Mouse.current.delta.ReadValue();
            player.Rotate(0f, delta.x * mouseSensitivity, 0f);
            pitch = Mathf.Clamp(pitch - delta.y * mouseSensitivity, -85f, 85f);
            playerCamera.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }
    }

    private void ResetEntrance()
    {
        if (entranceInteraction != null)
            entranceInteraction.ResetInteraction();
    }

    // IMGUI controls are created in code; no Canvas or EventSystem is needed.
    private void DrawSettings()
    {
        float scale = Mathf.Min(Screen.width / 520f, Screen.height / 440f, 1.3f);
        Matrix4x4 oldMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.TRS(
            new Vector3((Screen.width - 480f * scale) / 2f,
                        (Screen.height - 400f * scale) / 2f, 0f),
            Quaternion.identity, new Vector3(scale, scale, 1f));

        Color oldColor = GUI.color;
        GUI.color = new Color(0.06f, 0.08f, 0.11f, 0.98f);
        GUI.DrawTexture(new Rect(0, 0, 480, 400), Texture2D.whiteTexture);
        GUI.color = Color.white;
        GUIStyle heading = new GUIStyle(GUI.skin.label)
        { fontSize = 25, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        GUIStyle label = new GUIStyle(GUI.skin.label) { fontSize = 17 };
        GUIStyle button = new GUIStyle(GUI.skin.button) { fontSize = 17 };
        GUIStyle toggle = new GUIStyle(GUI.skin.toggle) { fontSize = 17 };
        GUI.Label(new Rect(15, 12, 450, 45), "ROUND SETTINGS", heading);

        // Feature 1: dropdown changes the target timing.
        GUI.Label(new Rect(25, 70, 430, 25), "Difficulty", label);
        if (GUI.Button(new Rect(25, 100, 430, 36), difficultyNames[difficulty] + "  v", button))
            difficultyOpen = !difficultyOpen;

        // Feature 2: slider sets the actual round length in whole seconds.
        GUI.Label(new Rect(25, 155, 430, 26), "Round duration: " + Mathf.RoundToInt(roundDuration) + " seconds", label);
        bool oldEnabled = GUI.enabled;
        GUI.enabled = oldEnabled && !difficultyOpen;
        roundDuration = Mathf.Clamp(Mathf.Round(GUI.HorizontalSlider(
            new Rect(25, 190, 430, 22), roundDuration, 15f, 60f)), 15f, 60f);
        GUI.enabled = oldEnabled;
        GUI.Label(new Rect(25, 213, 100, 24), "15 sec", label);
        GUI.Label(new Rect(395, 213, 70, 24), "60 sec", label);

        // Feature 3: toggle enables two independent targets.
        multiMoleMode = GUI.Toggle(new Rect(25, 255, 430, 32), multiMoleMode,
            "Multi-mole mode (two targets)", toggle);
        bool start = GUI.Button(new Rect(25, 318, 430, 48), "START GAME", button);

        // Draw dropdown options last, above the other controls.
        if (difficultyOpen)
        {
            // The overlay does not overlap the start button.
            GUI.DrawTexture(new Rect(25, 137, 430, 108), Texture2D.blackTexture);
            for (int i = 0; i < difficultyNames.Length; i++)
            {
                if (GUI.Button(new Rect(25, 137 + i * 36, 430, 36), difficultyNames[i], button))
                {
                    difficulty = i;
                    difficultyOpen = false;
                }
            }
        }
        GUI.color = oldColor;
        GUI.matrix = oldMatrix;
        if (start) StartConfiguredRound();
    }

    private void OnGUI()
    {
        if (phase == Phase.Idle)
            return;

        float factor = Mathf.Clamp(Screen.height / 720f, 0.75f, 1.5f);
        GUIStyle title = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Bold,
            fontSize = Mathf.RoundToInt(27 * factor)
        };
        title.normal.textColor = Color.white;

        GUIStyle giant = new GUIStyle(title) { fontSize = Mathf.RoundToInt(100 * factor) };
        giant.normal.textColor = Color.white;

        GUIStyle body = new GUIStyle(title) { fontSize = Mathf.RoundToInt(19 * factor) };
        body.normal.textColor = Color.white;

        if (phase == Phase.Settings)
        {
            DrawSettings();
            return;
        }

        if (phase == Phase.Countdown || phase == Phase.Results)
        {
            float w = Mathf.Min(Screen.width - 30f, 460f * factor);
            float h = phase == Phase.Countdown ? 220f * factor : 170f * factor;
            Rect panel = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
            Color old = GUI.color;
            GUI.color = new Color(0.04f, 0.05f, 0.07f, 0.9f);
            GUI.Box(panel, GUIContent.none);
            GUI.color = old;

            if (phase == Phase.Countdown)
            {
                GUI.Label(new Rect(panel.x, panel.y + 11f * factor, w, 45f * factor), "GET READY", title);
                GUI.Label(new Rect(panel.x, panel.y + 60f * factor, w, 130f * factor), countdownNumber.ToString(), giant);
            }
            else
            {
                GUI.Label(new Rect(panel.x, panel.y + 12f * factor, w, 48f * factor),
                    newRecord ? "NEW HIGH SCORE!" : "ROUND COMPLETE", title);
                GUI.Label(new Rect(panel.x, panel.y + 65f * factor, w, 38f * factor),
                    "Score: " + score + "     Best: " + highScore, body);
                GUI.Label(new Rect(panel.x, panel.y + 108f * factor, w, 33f * factor),
                    "Returning to spawn...", body);
            }
        }
        else if (phase == Phase.Playing)
        {
            GUIStyle status = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(20 * factor),
                fontStyle = FontStyle.Bold
            };
            status.normal.textColor = Color.white;
            GUI.Label(new Rect(16f, 12f, 340f * factor, 38f * factor),
                "Score: " + score + "    Time: " + Mathf.CeilToInt(secondsLeft), status);

            // Small aiming crosshair at the center of the screen.
            float x = Screen.width * 0.5f;
            float y = Screen.height * 0.5f;
            Color old = GUI.color;
            GUI.color = Color.black;
            GUI.DrawTexture(new Rect(x - 10f, y - 2f, 20f, 4f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(x - 2f, y - 10f, 4f, 20f), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(x - 8f, y - 1f, 16f, 2f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(x - 1f, y - 8f, 2f, 16f), Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
