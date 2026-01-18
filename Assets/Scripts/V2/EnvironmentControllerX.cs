using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.MLAgents;

public enum PlayerId
{
    T1_1, T1_2, T2_1, T2_2
}

public enum Team
{
    T1 = 1,
    T2 = 2
}

public enum Side
{
    Left,
    Right
}

public enum Role
{
    Receiver,
    Teammate,
    Opponent
}

public enum RewardCategory
{
    Terminal,
    Hitting,
    ReceiverProximity,
    KeyPosApproach,
    KeyPosStay,
    KeyPosPenalty,
    Other
}

public enum PointEndReason
{
    Unknown,
    Out,
    DoubleBounce,
    ServeFaultNoBounce,
    FirstBounceOwnSide,
    WallBeforeFloor,
    ServeMeshFault,
    PlayerDoubleTouch,
    PlayerTouchOpponent,
    NetDirect,
    NetAfterBounce
}

public class EnvironmentControllerX : MonoBehaviour
{
    [Header("Training Run Logging")]
    public bool EnableTrainingRunLogger = true;

    [Tooltip("Short tag included in the run folder name (useful to identify experiments).")]
    public string RunTag = "padel";

    [Tooltip("Optional: absolute/relative path to the trainer YAML used by mlagents-learn. If provided, it will be copied into the run folder.")]
    public string TrainerYamlPath = "";

    [Tooltip("Write sparse events to events.csv (hit/bounce/net/out/point).")]
    public bool LogEvents = true;

    [Tooltip("Show a small HUD in env 0 with the last episode summary + run folder path.")]
    public bool ShowRunHud = true;

    private float[,] episodeRewardSums; 
    private float receiverDistSum = 0f;
    private int receiverDistCount = 0;
    private int receiverSwitches = 0;
    private bool hasReceiver = false;
    private PlayerId lastReceiverId;

    private bool hasLastPoint = false;
    private Team lastWinnerTeam = Team.T1;
    private PointEndReason lastEndReason = PointEndReason.Unknown;
    private string lastEndMessage = "";

    private int episodeStartAcademyStep = 0;
    private float episodeStartRealtime = 0f;
    private Team episodeServerTeam = Team.T1;
    private Side episodeServerSide = Side.Right;
    private PlayerId episodeServerPlayer = PlayerId.T1_1;

    private string lastEpisodeSummaryLine = "";
    private string lastRunFolder = "";

    // RECOMPENSAS GLOBALES
    public const float WinningReward = 1f;
    public const float LosingReward = -1f;

    public const float ApproachingKeyPositionsReward = 0.001f;
    public const float StayingAroundKeyPositionsReward = 0.005f;

    public const float HittingBallReward = 0.2f;
    public const float SpeedReward = 0.001f;

    [Header("Key Positions reward decay")]
    public bool UseKeyPositionRewardDecay = true;
    public int KeyPositionDecayStartPoint = 0;
    public int KeyPositionDecayEndPoint = 8000;
    public float KeyPositionMinRewardMultiplier = 0f;

    private int pointCounter = 0;

    private bool simulationCompleted;
    public bool RecordingDemonstrations;

    public bool DebugMode;
    public bool logEnabled;

    // REFERENCIAS A OPTROS CONTROLADORES
    public ServeControllerX serveController;
    public ScoreControllerX scoreController;
    public BallControllerX ballController;
    public AgentsControllerX agentsController;
    public KeyPositionsController keyPositionsController;
    public TrajectoryController trajectoryController;

    // ═══════════════════════════════════════════════════════════════════
    // NUEVO: Referencia al Event Manager para emitir eventos
    // ═══════════════════════════════════════════════════════════════════
    public GameEventManager eventManager;

    public int environmentId;

    public Logger logger = new Logger();

    private void Start()
    {
        int catCount = System.Enum.GetValues(typeof(RewardCategory)).Length;
        episodeRewardSums = new float[2, catCount];

        if (EnableTrainingRunLogger && environmentId == 0)
        {
            TrainingRunLogger.Initialize(this);
            lastRunFolder = TrainingRunLogger.RunFolder;
        }

        episodeStartAcademyStep = SafeAcademyStepCount();
        episodeStartRealtime = Time.realtimeSinceStartup;

        if (serveController != null)
        {
            episodeServerTeam = serveController.GetServerTeam();
            episodeServerSide = serveController.GetServerSide();
            episodeServerPlayer = serveController.GetServerPlayerId();
        }

        if (keyPositionsController != null)
            keyPositionsController.ChangeDebugMode(DebugMode);
            
        // NUEVO: Inicializar estadísticas del primer episodio
        if (EnableTrainingRunLogger && TrainingRunLogger.IsInitialized && agentsController != null)
        {
            TrainingRunLogger.InitEpisodeStats(environmentId, agentsController.GetAllAgents());
        }
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Tab) && environmentId == 0)
        {
            DebugMode = !DebugMode;
            if (keyPositionsController != null)
                keyPositionsController.ChangeDebugMode(DebugMode);

            if (!DebugMode && trajectoryController != null)
                trajectoryController.ClearTrajectory();
        }
    }
    
    
    // NUEVO v3: Incrementar contador de pasos de simulación
    
    private void FixedUpdate()
    {
        if (EnableTrainingRunLogger && TrainingRunLogger.IsInitialized)
        {
            TrainingRunLogger.IncrementSimulationStep(environmentId);
        }
    }

    public void SetSimulationCompleted(bool value) => simulationCompleted = value;
    public bool GetSimulationCompleted() => simulationCompleted;

    private Team OtherTeam(Team team) => team == Team.T1 ? Team.T2 : Team.T1;
    public int GetEnvironmentId() => environmentId;

    // DECAY DE RECOMPENSAS POR POSICIONES CLAVE
    public float GetKeyPositionRewardMultiplier()
    {
        return ComputeKeyPositionRewardMultiplier(pointCounter);
    }

    private float ComputeKeyPositionRewardMultiplier(int counterValue)
    {
        if (!UseKeyPositionRewardDecay) return 1f;
        if (counterValue <= KeyPositionDecayStartPoint) return 1f;
        if (counterValue >= KeyPositionDecayEndPoint) return KeyPositionMinRewardMultiplier;

        float t = (float)(counterValue - KeyPositionDecayStartPoint) /
                  (float)(KeyPositionDecayEndPoint - KeyPositionDecayStartPoint);

        return Mathf.Lerp(1f, KeyPositionMinRewardMultiplier, t);
    }

    // CONTROL DE SAQUE Y POSICIONES INICIALES DE JUGADORES
    public void SwitchServerSide() => serveController.SwitchServerSide();
    public void UpdateServerSide(Side side) => serveController.UpdateServerSide(side);
    public void SwitchServerTeam() => serveController.SwitchServerTeam();
    public void SwitchServerPlayer() => serveController.SwitchServerPlayer();

    public void BounceOnService() => ballController.BounceOnService();
    public bool BallCanBeServed() => ballController.BallCanBeServed();

    public void ServeBall(Team team, Side side, Vector3 force, PlayerId serverPlayer)
    {
        ballController.ServeBall(team, side, force, serverPlayer);
    }

    public void ServeBall(Team team, Side side, Vector3 force)
    {
        ballController.ServeBall(team, side, force, PlayerId.T1_1);
    }

    // GOLPE DE LA BOLA
    public void HitBall(Team team, Vector3 force, int hitType, PlayerId hitterId)
    {
        ballController.HitBall(team, force, hitType, hitterId);
    }

    public void HitBall(Team team, Vector3 force, int hitType)
    {
        ballController.HitBall(team, force, hitType, PlayerId.T1_1);
    }

    public Vector3 GetBallLocalPosition() => ballController.GetBallLocalPosition();
    public bool BallIsLocked() => ballController.BallIsLocked();
    public bool PointJustGiven() => ballController.PointJustGiven();
    public Team GetLastHitByTeam() => ballController.GetLastHitByTeam();

    public Vector3 CalculateForce(Team team, float yMax, float xGrid, float zGrid, int hitType)
    {
        return ballController.CalculateForce(team, yMax, xGrid, zGrid, hitType);
    }

    public Vector3 GetCenterField() => ballController.centerField;

// INFORMACIÓN Y CONTROL DE AGENTES
    public float GetMaxspeed_Agent() => agentsController.padelAgentsList[0].Maxspeed;

    public void AllowPlayersMovement() => agentsController.AllowPlayersMovement();
    public void StopPlayersMovement() => agentsController.StopPlayersMovement();

    public void CalculateKeyPositionsRelatedRewards(PadelAgentX player)
    {
        keyPositionsController.CalculateKeyPositionsRelatedRewards(player);
    }

    public PlayerId GetNearestPlayerToPosition(Vector2 position)
    {
        return agentsController.GetNearestPlayerToPosition(position);
    }

    // GESTION DE PUNTOS Y RECOMPENSAS
    public void GivePoint(Team team, PointEndReason reason, string debugMessage)
    {
        hasLastPoint = true;
        lastWinnerTeam = team;
        lastEndReason = reason;
        lastEndMessage = debugMessage;

        if (environmentId == 0 && logEnabled && !string.IsNullOrEmpty(debugMessage))
        {
            Debug.Log($"[{reason}] {debugMessage}");
        }

        // Terminal rewards (NO decay)
        agentsController.AddTeamRewards(team, WinningReward);
        agentsController.AddTeamRewards(OtherTeam(team), LosingReward);

        TrackTeamReward(team, RewardCategory.Terminal, WinningReward);
        TrackTeamReward(OtherTeam(team), RewardCategory.Terminal, LosingReward);

        scoreController.GivePoint(team); 
    }

    public void AddTeamRewards(Team team, float reward) => AddTeamRewards(team, reward, RewardCategory.Other);

    public void AddTeamRewards(Team team, float reward, RewardCategory category)
    {
        float multiplier = GetKeyPositionRewardMultiplier();
        float scaledReward = reward * multiplier;

        agentsController.AddTeamRewards(team, scaledReward);
        TrackTeamReward(team, category, scaledReward);
    }

    // CICLO DE EPISODIOS
    public void ResetScene()
    {
        int endedEpisodeIdx = pointCounter;
        float endedEpisodeShapingMultiplier = ComputeKeyPositionRewardMultiplier(endedEpisodeIdx);

        if (EnableTrainingRunLogger && TrainingRunLogger.IsInitialized)
        {
            LogEpisodeIfReady(endedEpisodeIdx, endedEpisodeShapingMultiplier);
        }

        if (hasLastPoint)
        {
            LogTensorboardEpisodeStats(endedEpisodeShapingMultiplier, endedEpisodeIdx);
        }

        pointCounter++;

        if (environmentId == 0 && logEnabled && pointCounter % 1000 == 0)
        {
            float multDebug = GetKeyPositionRewardMultiplier();
            Debug.Log($"[ENV {environmentId}] Points/Episodes: {pointCounter} | Shaping multiplier: {multDebug}");
        }

        if (Academy.IsInitialized)
        {
            var stats = Academy.Instance.StatsRecorder;
            float mult = GetKeyPositionRewardMultiplier();

            stats.Add("env/points", pointCounter);
            stats.Add("env/shaping_multiplier", mult);
        }

        agentsController.EndAgentsEpisodes();

        agentsController.UpdateAgentsPosition(serveController.GetServerSide(), serveController.GetServerPlayerId());
        ballController.UpdateBallPosition(serveController.GetServerTeam(), serveController.GetServerSide());

        serveController.SetHasToServe(true);
        serveController.SetHasToBounce(true);

        if (ballController != null)
            ballController.ResetEpisodeCounters();

        episodeStartAcademyStep = SafeAcademyStepCount();
        episodeStartRealtime = Time.realtimeSinceStartup;

        if (serveController != null)
        {
            episodeServerTeam = serveController.GetServerTeam();
            episodeServerSide = serveController.GetServerSide();
            episodeServerPlayer = serveController.GetServerPlayerId();
        }

        ResetEpisodeAccumulators();
        
        // NUEVO: Inicializar estadísticas del nuevo episodio
        
        if (EnableTrainingRunLogger && TrainingRunLogger.IsInitialized && agentsController != null)
        {
            TrainingRunLogger.InitEpisodeStats(environmentId, agentsController.GetAllAgents());
        }

        // NUEVO: Emitir evento de inicio de punto
        if (eventManager != null)
        {
            var eventData = new GameEventData(GameEventType.PointStarted);
            eventManager.TriggerEvent(eventData);
        }
    }

    public void PauseForDuration(float duration)
    {
        Time.timeScale = 0f;
        StartCoroutine(ResumeAfterDelay(duration));
    }

    private IEnumerator ResumeAfterDelay(float duration)
    {
        yield return new WaitForSecondsRealtime(duration);
        Time.timeScale = 1f;
    }

    // POSICIONES CLAVE Y TRAZADO DE TRAYECTORIAS
    public void AnalyzeKeyPosition(Vector3 ghostBallLocalPosition, float timeMargin, Team hitByTeam)
    {
        keyPositionsController.AnalyzeKeyPosition(ghostBallLocalPosition, timeMargin, hitByTeam);
    }

    public void ClearTrajectory() => trajectoryController.ClearTrajectory();

    public void SimulateTrajectory(Vector3 pos, Vector3 velocity, Team hitByTeam, BallControllerX.Efecto efecto)
    {
        trajectoryController.SimulateTrajectory(pos, velocity, hitByTeam, efecto);
    }

    public void ClearKeyPositions() => keyPositionsController.ClearKeyPositions();

    public void UpdatePlayersRoles(Team hitByTeam)
    {
        keyPositionsController.UpdatePlayersRoles(hitByTeam);
    }

    // REWARD TRACKING AND LOGGING
    private int TeamIndex(Team team) => (team == Team.T1) ? 0 : 1;

    public int GetCurrentEpisodeIndex() => pointCounter;

    public void TrackTeamReward(Team team, RewardCategory category, float reward)
    {
        if (episodeRewardSums == null) return;
        episodeRewardSums[TeamIndex(team), (int)category] += reward;
    }

    public void TrackReceiverDistance(float distToBall)
    {
        receiverDistSum += distToBall;
        receiverDistCount += 1;
    }

    public void NotifyReceiverAssigned(PlayerId receiverId)
    {
        if (!hasReceiver)
        {
            hasReceiver = true;
            lastReceiverId = receiverId;
            return;
        }

        if (lastReceiverId != receiverId)
        {
            receiverSwitches += 1;
            lastReceiverId = receiverId;
        }
    }

    private void ResetEpisodeAccumulators()
    {
        if (episodeRewardSums != null)
        {
            for (int t = 0; t < 2; t++)
            {
                for (int c = 0; c < episodeRewardSums.GetLength(1); c++)
                {
                    episodeRewardSums[t, c] = 0f;
                }
            }
        }

        receiverDistSum = 0f;
        receiverDistCount = 0;
        receiverSwitches = 0;
        hasReceiver = false;

        hasLastPoint = false;
        lastEndReason = PointEndReason.Unknown;
        lastEndMessage = "";
    }

    private int SafeAcademyStepCount()
    {
        try { return Academy.Instance.StepCount; }
        catch { return 0; }
    }

    
    // MODIFICADO: LogEpisodeIfReady con todas las métricas nuevas
    
    private void LogEpisodeIfReady(int endedEpisodeIdx, float endedEpisodeShapingMultiplier)
    {
        if (!EnableTrainingRunLogger || !TrainingRunLogger.IsInitialized) return;
        if (!hasLastPoint) return;

        int hitsT1 = 0, hitsT2 = 0, hitsT1_1 = 0, hitsT1_2 = 0, hitsT2_1 = 0, hitsT2_2 = 0;
        int bounces = 0, netHits = 0, wallHits = 0, outs = 0;

        if (ballController != null)
        {
            hitsT1 = ballController.EpisodeHitsT1;
            hitsT2 = ballController.EpisodeHitsT2;
            hitsT1_1 = ballController.EpisodeHitsT1_1;
            hitsT1_2 = ballController.EpisodeHitsT1_2;
            hitsT2_1 = ballController.EpisodeHitsT2_1;
            hitsT2_2 = ballController.EpisodeHitsT2_2;

            bounces = ballController.EpisodeBounces;
            netHits = ballController.EpisodeNetHits;
            wallHits = ballController.EpisodeWallHits;
            outs = ballController.EpisodeOuts;
        }

        int endStep = SafeAcademyStepCount();
        int rallySteps = Mathf.Max(0, endStep - episodeStartAcademyStep);
        float rallySeconds = Mathf.Max(0f, Time.realtimeSinceStartup - episodeStartRealtime);

        float terminalT1 = episodeRewardSums[0, (int)RewardCategory.Terminal];
        float terminalT2 = episodeRewardSums[1, (int)RewardCategory.Terminal];
        float hittingT1 = episodeRewardSums[0, (int)RewardCategory.Hitting];
        float hittingT2 = episodeRewardSums[1, (int)RewardCategory.Hitting];
        float proxT1 = episodeRewardSums[0, (int)RewardCategory.ReceiverProximity];
        float proxT2 = episodeRewardSums[1, (int)RewardCategory.ReceiverProximity];
        float kpaT1 = episodeRewardSums[0, (int)RewardCategory.KeyPosApproach];
        float kpaT2 = episodeRewardSums[1, (int)RewardCategory.KeyPosApproach];
        float kpsT1 = episodeRewardSums[0, (int)RewardCategory.KeyPosStay];
        float kpsT2 = episodeRewardSums[1, (int)RewardCategory.KeyPosStay];
        float kppT1 = episodeRewardSums[0, (int)RewardCategory.KeyPosPenalty];
        float kppT2 = episodeRewardSums[1, (int)RewardCategory.KeyPosPenalty];
        float otherT1 = episodeRewardSums[0, (int)RewardCategory.Other];
        float otherT2 = episodeRewardSums[1, (int)RewardCategory.Other];

        float totalT1 = terminalT1 + hittingT1 + proxT1 + kpaT1 + kpsT1 + kppT1 + otherT1;
        float totalT2 = terminalT2 + hittingT2 + proxT2 + kpaT2 + kpsT2 + kppT2 + otherT2;

        float avgReceiverDist = (receiverDistCount > 0) ? (receiverDistSum / receiverDistCount) : 0f;

        // NUEVO: Obtener estadísticas adicionales del logger        
        var (playerStats, hitTypes, eventStats, avgBallSpeed, lastHitter, simSteps) = 
            TrainingRunLogger.GetEpisodeStats(environmentId);

        // Posiciones finales y decisiones por jugador
        float t1_1_x = 0, t1_1_z = 0, t1_2_x = 0, t1_2_z = 0;
        float t2_1_x = 0, t2_1_z = 0, t2_2_x = 0, t2_2_z = 0;
        float t1_1_dist = 0, t1_2_dist = 0, t2_1_dist = 0, t2_2_dist = 0;
        int t1_1_dec = 0, t1_2_dec = 0, t2_1_dec = 0, t2_2_dec = 0;

        if (playerStats != null)
        {
            if (playerStats.ContainsKey(PlayerId.T1_1))
            {
                t1_1_x = playerStats[PlayerId.T1_1].FinalPosition.x;
                t1_1_z = playerStats[PlayerId.T1_1].FinalPosition.z;
                t1_1_dist = playerStats[PlayerId.T1_1].DistanceTraveled;
                t1_1_dec = playerStats[PlayerId.T1_1].Decisions;
            }
            if (playerStats.ContainsKey(PlayerId.T1_2))
            {
                t1_2_x = playerStats[PlayerId.T1_2].FinalPosition.x;
                t1_2_z = playerStats[PlayerId.T1_2].FinalPosition.z;
                t1_2_dist = playerStats[PlayerId.T1_2].DistanceTraveled;
                t1_2_dec = playerStats[PlayerId.T1_2].Decisions;
            }
            if (playerStats.ContainsKey(PlayerId.T2_1))
            {
                t2_1_x = playerStats[PlayerId.T2_1].FinalPosition.x;
                t2_1_z = playerStats[PlayerId.T2_1].FinalPosition.z;
                t2_1_dist = playerStats[PlayerId.T2_1].DistanceTraveled;
                t2_1_dec = playerStats[PlayerId.T2_1].Decisions;
            }
            if (playerStats.ContainsKey(PlayerId.T2_2))
            {
                t2_2_x = playerStats[PlayerId.T2_2].FinalPosition.x;
                t2_2_z = playerStats[PlayerId.T2_2].FinalPosition.z;
                t2_2_dist = playerStats[PlayerId.T2_2].DistanceTraveled;
                t2_2_dec = playerStats[PlayerId.T2_2].Decisions;
            }
        }

        // Posición final de la bola
        float ballFinalX = 0, ballFinalY = 0, ballFinalZ = 0;
        if (ballController != null && ballController.ballRb != null)
        {
            Vector3 ballPos = ballController.ballRb.transform.localPosition;
            ballFinalX = ballPos.x;
            ballFinalY = ballPos.y;
            ballFinalZ = ballPos.z;
        }

        string line = string.Join(",",
            // Identificación
            TrainingRunLogger.CsvEscape(TrainingRunLogger.RunId),
            TrainingRunLogger.CsvEscape(DateTime.UtcNow.ToString("o")),
            TrainingRunLogger.I(environmentId),
            TrainingRunLogger.I(endedEpisodeIdx),
            // Resultado
            TrainingRunLogger.CsvEscape(lastWinnerTeam.ToString()),
            TrainingRunLogger.CsvEscape(episodeServerTeam.ToString()),
            TrainingRunLogger.CsvEscape(episodeServerPlayer.ToString()),
            TrainingRunLogger.CsvEscape(lastEndReason.ToString()),
            // Duración
            TrainingRunLogger.I(rallySteps),
            TrainingRunLogger.F(rallySeconds),
            TrainingRunLogger.I(simSteps),
            // Contadores de golpes
            TrainingRunLogger.I(hitsT1),
            TrainingRunLogger.I(hitsT2),
            TrainingRunLogger.I(hitsT1_1),
            TrainingRunLogger.I(hitsT1_2),
            TrainingRunLogger.I(hitsT2_1),
            TrainingRunLogger.I(hitsT2_2),
            // Contadores de eventos
            TrainingRunLogger.I(bounces),
            TrainingRunLogger.I(netHits),
            TrainingRunLogger.I(wallHits),
            TrainingRunLogger.I(outs),
            // Tipos de golpe 
            TrainingRunLogger.I(hitTypes?.Flat ?? 0),
            TrainingRunLogger.I(hitTypes?.Slice ?? 0),
            TrainingRunLogger.I(hitTypes?.Topspin ?? 0),
            TrainingRunLogger.I(hitTypes?.Lob ?? 0),
            TrainingRunLogger.I(hitTypes?.Smash ?? 0),
            // Información adicional
            TrainingRunLogger.CsvEscape(lastHitter.ToString()),
            TrainingRunLogger.F(avgBallSpeed),
            // Posiciones finales de jugadores 
            TrainingRunLogger.F(t1_1_x),
            TrainingRunLogger.F(t1_1_z),
            TrainingRunLogger.F(t1_2_x),
            TrainingRunLogger.F(t1_2_z),
            TrainingRunLogger.F(t2_1_x),
            TrainingRunLogger.F(t2_1_z),
            TrainingRunLogger.F(t2_2_x),
            TrainingRunLogger.F(t2_2_z),
            // Distancias recorridas 
            TrainingRunLogger.F(t1_1_dist),
            TrainingRunLogger.F(t1_2_dist),
            TrainingRunLogger.F(t2_1_dist),
            TrainingRunLogger.F(t2_2_dist),
            // Decisiones por jugador (crítico para v2)
            TrainingRunLogger.I(t1_1_dec),
            TrainingRunLogger.I(t1_2_dec),
            TrainingRunLogger.I(t2_1_dec),
            TrainingRunLogger.I(t2_2_dec),
            // Decay y recompensas
            TrainingRunLogger.F(endedEpisodeShapingMultiplier),
            TrainingRunLogger.F(terminalT1),
            TrainingRunLogger.F(terminalT2),
            TrainingRunLogger.F(hittingT1),
            TrainingRunLogger.F(hittingT2),
            TrainingRunLogger.F(proxT1),
            TrainingRunLogger.F(proxT2),
            TrainingRunLogger.F(kpaT1),
            TrainingRunLogger.F(kpaT2),
            TrainingRunLogger.F(kpsT1),
            TrainingRunLogger.F(kpsT2),
            TrainingRunLogger.F(kppT1),
            TrainingRunLogger.F(kppT2),
            TrainingRunLogger.F(otherT1),
            TrainingRunLogger.F(otherT2),
            TrainingRunLogger.F(totalT1),
            TrainingRunLogger.F(totalT2),
            // Métricas de coordinación
            TrainingRunLogger.F(avgReceiverDist),
            TrainingRunLogger.I(receiverSwitches),
            // Posición final de la bola
            TrainingRunLogger.F(ballFinalX),
            TrainingRunLogger.F(ballFinalY),
            TrainingRunLogger.F(ballFinalZ)
        );

        TrainingRunLogger.LogEpisode(line);
        lastEpisodeSummaryLine = line;
    }

    private void LogTensorboardEpisodeStats(float endedEpisodeShapingMultiplier, int endedEpisodeIdx)
    {
        try
        {
            var stats = Academy.Instance.StatsRecorder;

            stats.Add("env/points", endedEpisodeIdx + 1);
            stats.Add("env/shaping_multiplier", endedEpisodeShapingMultiplier);

            stats.Add("performance/win_t1", (lastWinnerTeam == Team.T1) ? 1f : 0f);
            stats.Add("performance/win_t2", (lastWinnerTeam == Team.T2) ? 1f : 0f);
            stats.Add("performance/winner_signed", (lastWinnerTeam == Team.T1) ? 1f : -1f);

            stats.Add("reward/terminal_t1", episodeRewardSums[0, (int)RewardCategory.Terminal]);
            stats.Add("reward/terminal_t2", episodeRewardSums[1, (int)RewardCategory.Terminal]);
            stats.Add("reward/hitting_t1", episodeRewardSums[0, (int)RewardCategory.Hitting]);
            stats.Add("reward/hitting_t2", episodeRewardSums[1, (int)RewardCategory.Hitting]);
            stats.Add("reward/receiver_proximity_t1", episodeRewardSums[0, (int)RewardCategory.ReceiverProximity]);
            stats.Add("reward/receiver_proximity_t2", episodeRewardSums[1, (int)RewardCategory.ReceiverProximity]);
            stats.Add("reward/keypos_approach_t1", episodeRewardSums[0, (int)RewardCategory.KeyPosApproach]);
            stats.Add("reward/keypos_approach_t2", episodeRewardSums[1, (int)RewardCategory.KeyPosApproach]);
            stats.Add("reward/keypos_stay_t1", episodeRewardSums[0, (int)RewardCategory.KeyPosStay]);
            stats.Add("reward/keypos_stay_t2", episodeRewardSums[1, (int)RewardCategory.KeyPosStay]);
            stats.Add("reward/keypos_penalty_t1", episodeRewardSums[0, (int)RewardCategory.KeyPosPenalty]);
            stats.Add("reward/keypos_penalty_t2", episodeRewardSums[1, (int)RewardCategory.KeyPosPenalty]);
        }
        catch
        {
            // ignore
        }
    }

    private void OnApplicationQuit()
    {
        if (EnableTrainingRunLogger && environmentId == 0)
        {
            TrainingRunLogger.Shutdown();
        }
    }

    private void OnGUI()
    {
        if (!ShowRunHud || environmentId != 0) return;
        if (!EnableTrainingRunLogger || !TrainingRunLogger.IsInitialized) return;

        GUI.Label(new Rect(10, 10, 1200, 20), $"Run folder: {TrainingRunLogger.RunFolder}");
        if (!string.IsNullOrEmpty(lastEpisodeSummaryLine))
        {
            GUI.Label(new Rect(10, 30, 1200, 20), $"Last episode: {lastEpisodeSummaryLine}");
        }
    }
}


public class Action
{
    public string time;
    public long seconds;
    public int team;
    public int player;
    public float Zpos;
    public float Xpos;
    public float xGrid;
    public float zGrid;
    public int hitType;
    public Vector3[] playerPositions;

    public Action(string _time,
                  long _seconds,
                  int _team,
                  int _player,
                  float _Zpos,
                  float _Xpos,
                  float _xGrid,
                  float _zGrid,
                  int _hitType,
                  Vector3[] _playerPositions)
    {
        time = _time;
        seconds = _seconds;
        team = _team;
        player = _player;
        Zpos = _Zpos;
        Xpos = _Xpos;
        xGrid = _xGrid;
        zGrid = _zGrid;
        hitType = _hitType;
        playerPositions = _playerPositions;
    }
}

public class State
{
    public string time;
    public long seconds;
    public Vector3[] playerPositions;
    public Vector3 ballPosition;

    public State(string _time,
                 long _seconds,
                 Vector3[] _playerPositions,
                 Vector3 _ballPosition)
    {
        time = _time;
        seconds = _seconds;
        playerPositions = _playerPositions;
        ballPosition = _ballPosition;
    }
}

public class Logger
{
    private const int STEPS = 1000;

    public List<Action> actions = new List<Action>();
    public List<State> states = new List<State>();

    private static readonly string folder = Path.Combine(Application.dataPath, "Logs");

    public void LogAction(int team,
                          int player,
                          float Xtarget,
                          float Ztarget,
                          float xGrid,
                          float zGrid,
                          int hitType,
                          Vector3[] playerPositions)
    {
        var now = DateTimeOffset.Now;
        actions.Add(new Action(
            DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss.fff"),
            now.ToUnixTimeMilliseconds(),
            team,
            player,
            Ztarget,
            Xtarget,
            xGrid,
            zGrid,
            hitType,
            playerPositions));

        if (actions.Count % STEPS == 0)
        {
            SaveActions();
        }
    }

    public void LogState(Vector3[] playerPositions, Vector3 ballPosition)
    {
        var now = DateTimeOffset.Now;
        states.Add(new State(
            DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss.fff"),
            now.ToUnixTimeMilliseconds(),
            playerPositions,
            ballPosition));

        if (states.Count % STEPS == 0)
        {
            SaveStates();
        }
    }

    public void SaveActions()
    {
        string fileName = "actionLog.csv";
        string fullPath = Path.Combine(folder, fileName);

        Directory.CreateDirectory(folder);

        string[] rows = new string[actions.Count];
        for (int i = 0; i < actions.Count; i++)
        {
            Action a = actions[i];
            string row = $"{a.time};{a.seconds};{a.team};{a.player};{a.Zpos};{a.Xpos};{a.xGrid};{a.zGrid};{a.hitType};";
            for (int j = 0; j < a.playerPositions.Length; j++)
            {
                Vector3 p = a.playerPositions[j];
                row += $"{p.x};{p.z};";
            }
            rows[i] = row;
        }

        File.WriteAllLines(fullPath, rows);
    }

    public void SaveStates()
    {
        string fileName = "stateLog.csv";
        string fullPath = Path.Combine(folder, fileName);

        Directory.CreateDirectory(folder);

        string[] rows = new string[states.Count];
        for (int i = 0; i < states.Count; i++)
        {
            State s = states[i];
            rows[i] = $"{s.time};{s.seconds};";
            for (int j = 0; j < s.playerPositions.Length; j++)
            {
                Vector3 p = s.playerPositions[j];
                rows[i] += $"{p.x};{p.z};";
            }
            rows[i] += $"{s.ballPosition.x};{s.ballPosition.y};{s.ballPosition.z}";
        }

        File.WriteAllLines(fullPath, rows);
    }
}