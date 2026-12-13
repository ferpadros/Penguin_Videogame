using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public class LogicScript : MonoBehaviour
{
    [Header("Win condition")]
    public float gameDurationSeconds = 300f;
    public EggScript eggController;
    [SerializeField] private SurvivalHud survivalHud;

    private readonly List<IPenguin> penguins = new List<IPenguin>();
    private GameObject gameOverPanel;
    private GameObject winPanel;
    private float elapsed;
    private bool useSurvivalHud;
    private bool waitingForStart;
    private bool roundFinished;
    private bool restarting;

    public float ElapsedSeconds => elapsed;
    public float SecondsRemaining => Mathf.Max(0f, gameDurationSeconds - elapsed);

    private static bool IsTraining => Unity.MLAgents.Academy.IsInitialized
        && Unity.MLAgents.Academy.Instance.IsCommunicatorOn;

    void Awake()
    {
        // A trainer owns the time scale while running episodes.
        if (!IsTraining) Time.timeScale = 1f;
        AudioListener.pause = false;
    }

    void Start()
    {
        // Mute while training: audio isn't sped up with timeScale, so sounds just pile up.
        // In Start, not Awake: by now the RL agent has connected to the trainer.
        AudioListener.volume = IsTraining ? 0f : 1f;

        useSurvivalHud = survivalHud != null && survivalHud.isActiveAndEnabled && !IsTraining;
        if (useSurvivalHud)
        {
            waitingForStart = true;
            Time.timeScale = 0f;
            survivalHud.ShowBriefing(this);
            return;
        }

        Canvas canvas = FindFirstObjectByType<Canvas>();
        if (canvas != null)
        {
            gameOverPanel = canvas.transform.Find("GameOver")?.gameObject;
            winPanel = canvas.transform.Find("Win")?.gameObject;
        }

        FindPenguins();
    }

    public void BeginRound()
    {
        if (!waitingForStart) return;

        FindPenguins();
        waitingForStart = false;
        Time.timeScale = 1f;
    }

    private void FindPenguins()
    {
        penguins.Clear();
        foreach (GameObject penguinObject in GameObject.FindGameObjectsWithTag("Penguin"))
        {
            IPenguin penguin = penguinObject.GetComponentInParent<IPenguin>();
            if (penguin != null && !penguins.Contains(penguin)) penguins.Add(penguin);
        }

        if (penguins.Count == 0)
            Debug.LogWarning("LogicScript: no objects tagged Penguin with a penguin script were found.");
    }

    public void Update()
    {
        if (restarting || waitingForStart || roundFinished) return;

        elapsed += Time.deltaTime;
        if (elapsed >= gameDurationSeconds)
        {
            Debug.Log("WIN");
            Win();
            return;
        }

        if (!eggController.IsEggFine())
        {
            string eggReason = eggController.eaten ? "EGG_EATEN" : "EGG_FROZEN";
            Debug.Log($"Termination reason: {eggReason}");
            GameOver(true, eggReason);
            return;
        }

        foreach (IPenguin penguin in penguins)
        {
            if (penguin.GetHungerLevel() > 0) continue;

            string reason = penguin is PlayerScript ? "PLAYER_HUNGER"
                : penguin is RLAgentScript ? "RL_HUNGER" : "BT_HUNGER";
            Debug.Log($"Termination reason: {reason}");
            GameOver(true, reason);
            return;
        }
    }

    public void GameOver(bool penalizeAgent = false, string reason = "GAME OVER")
    {
        if (restarting || waitingForStart || roundFinished) return;
        if (IsTraining)
        {
            restarting = true;
            if (penalizeAgent)
            {
                foreach (IPenguin penguin in penguins)
                {
                    if (penguin is RLAgentScript agent) agent.OnGameOver(reason);
                }
            }

            PlayAgain();
            return;
        }

        string message = reason switch
        {
            "EGG_EATEN" => "A skua got the egg.",
            "EGG_FROZEN" => "The egg froze.",
            "PLAYER_HUNGER" => "You ran out of food.",
            "BT_HUNGER" or "RL_HUNGER" => "Your partner ran out of food.",
            _ => "The colony did not survive."
        };
        FinishRound(false, message);
    }

    public void Win()
    {
        if (restarting || waitingForStart || roundFinished) return;
        if (IsTraining)
        {
            restarting = true;
            foreach (IPenguin penguin in penguins)
            {
                if (penguin is RLAgentScript agent) agent.OnWin();
            }

            PlayAgain();
            return;
        }

        FinishRound(true, "Both penguins survived and the egg is safe.");
    }

    private void FinishRound(bool won, string message)
    {
        roundFinished = true;
        Time.timeScale = 0f;
        AudioListener.pause = true;

        if (useSurvivalHud) survivalHud.ShowResult(won, message);
        else (won ? winPanel : gameOverPanel)?.SetActive(true);
    }

    public void PlayAgain()
    {
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }
}
