using System;
using System.Collections.Generic;
using UnityEngine;


public enum GameEventType
{
    // EVENTOS DE LA BOLA
    BallHitByTeam = 0,          // Un equipo golpeó la bola
    BallBouncedFloor = 1,       // La bola botó en el suelo
    BallBouncedWall = 2,        // La bola rebotó en pared
    BallCrossedNet = 3,         // La bola cruzó la red
    
    // EVENTOS DE PROXIMIDAD
    BallEnteredPlayerRange = 4, // La bola entró en rango de un jugador
    BallExitedPlayerRange = 5,  // La bola salió del rango de un jugador
    
    // EVENTOS DE ESTADO
    RoleChanged = 6,            // Cambió el rol de un jugador
    PointStarted = 7,           // Comenzó un nuevo punto
    ServeExecuted = 8,          // Se ejecutó el saque
    
    // FALLBACK
    TimeoutFallback = 9         // Pasó tiempo sin eventos 
}

public class GameEventData
{
    public GameEventType EventType { get; private set; }
    public float Timestamp { get; private set; }
    public Team? TeamInvolved { get; set; }
    public PlayerId? PlayerInvolved { get; set; }
    public Vector3? Position { get; set; }
    public int? BounceCount { get; set; }
    public Role? NewRole { get; set; }
    public Role? OldRole { get; set; }
    
    public GameEventData(GameEventType eventType)
    {
        EventType = eventType;
        Timestamp = Time.time;
    }
    
    public override string ToString()
    {
        return $"[Event:{EventType}|Team:{TeamInvolved}|Player:{PlayerInvolved}|Pos:{Position}]";
    }
}


public class GameEventManager : MonoBehaviour
{
    [Header("Referencias")]
    public EnvironmentControllerX environmentController;
    public AgentsControllerX agentsController;
    public BallControllerX ballController;
    
    [Header("Configuración de Eventos")]
    [Tooltip("Tiempo máximo sin eventos antes de forzar una decisión (segundos)")]
    public float fallbackTimeout = 0.3f;
    
    [Tooltip("Tiempo mínimo entre decisiones del mismo agente (segundos)")]
    public float minDecisionInterval = 0.02f;
    
    [Tooltip("Activar logs de eventos para debug")]
    public bool logEvents = false;
    
    [Header("Configuración de Decisiones por Evento")]
    [Tooltip("Todos deciden en BallHit")]
    public bool allDecideOnHit = true;
    
    [Tooltip("Todos deciden en BallBounce")]
    public bool allDecideOnBounce = true;
    
    [Tooltip("Todos deciden en NetCross")]
    public bool allDecideOnNetCross = true;

    //REFERENCIAS
    private float lastEventTime;
    private Dictionary<PlayerId, float> lastDecisionTime = new Dictionary<PlayerId, float>();
    
    private Dictionary<PlayerId, PadelAgentX> agents = new Dictionary<PlayerId, PadelAgentX>();
    
    private Queue<GameEventData> recentEvents = new Queue<GameEventData>();
    private const int MaxEventHistory = 10;
    
    private float lastBallZ;
    private bool ballCrossedNetThisRally = false;
    private bool isInitialized = false;
    
    public event Action<GameEventData> OnGameEvent;
    
    // ESTADÍSTICAS
    public int TotalEventsTriggered { get; private set; } = 0;
    public int TotalDecisionsRequested { get; private set; } = 0;
    
    private void Start()
    {
        InitializeIfNeeded();
    }
    
    private void InitializeIfNeeded()
    {
        if (isInitialized) return;
        if (agentsController == null) return;
        
        foreach (PadelAgentX agent in agentsController.GetAllAgents())
        {
            if (agent == null) continue;
            agents[agent.playerId] = agent;
            lastDecisionTime[agent.playerId] = -999f;
        }
        
        lastEventTime = Time.time;
        lastBallZ = 0f;
        isInitialized = true;
        
        if (logEvents && environmentController != null && environmentController.environmentId == 0)
        {
            Debug.Log("[GameEventManager] Initialized with " + agents.Count + " agents");
        }
    }
    
    private void FixedUpdate()
    {
        InitializeIfNeeded();
        if (!isInitialized) return;
        
        CheckNetCrossing();
        
        //APLICACIÓN DE TIMEOUT FALLBACK
        if (Time.time - lastEventTime > fallbackTimeout)
        {
            TriggerEvent(new GameEventData(GameEventType.TimeoutFallback));
        }
    }

    private void CheckNetCrossing()
    {
        if (ballController == null) return;
        
        Vector3 ballPos = ballController.GetBallLocalPosition();
        float currentZ = ballPos.z;
        float netZ = 0f; 
        
        bool wasOnT1Side = lastBallZ < netZ;
        bool isOnT1Side = currentZ < netZ;
        
        bool ballInPlay = ballPos.y < 10f && ballPos.y > 0f;
        
        if (wasOnT1Side != isOnT1Side && !ballCrossedNetThisRally && ballInPlay)
        {
            ballCrossedNetThisRally = true;
            
            var eventData = new GameEventData(GameEventType.BallCrossedNet)
            {
                Position = ballPos
            };
            TriggerEvent(eventData);
        }
        
        lastBallZ = currentZ;
    }
    
    public void ResetNetCrossing()
    {
        ballCrossedNetThisRally = false;
        lastBallZ = 0f;
    }
    
    public void TriggerEvent(GameEventData eventData)
    {
        if (!isInitialized) return;
        
        if (environmentController != null && TrainingRunLogger.IsInitialized)
        {
            TrainingRunLogger.RecordGameEvent(environmentController.environmentId, (int)eventData.EventType);
        }
        
        lastEventTime = Time.time;
        TotalEventsTriggered++;
        
        recentEvents.Enqueue(eventData);
        if (recentEvents.Count > MaxEventHistory)
        {
            recentEvents.Dequeue();
        }
        
        if (logEvents && environmentController != null && environmentController.environmentId == 0)
        {
            Debug.Log($"[GameEventManager] {eventData}");
        }
        
        OnGameEvent?.Invoke(eventData);
        
        List<PadelAgentX> agentsToDecide = DetermineAgentsForEvent(eventData);
        
        // SOLICITAR DECISIONES
        foreach (PadelAgentX agent in agentsToDecide)
        {
            RequestAgentDecision(agent, eventData);
        }
    }
    
    private List<PadelAgentX> DetermineAgentsForEvent(GameEventData eventData)
    {
        List<PadelAgentX> agentsToDecide = new List<PadelAgentX>();
        
        switch (eventData.EventType)
        {
            // EVENTOS DE LA BOLA
            
            case GameEventType.BallHitByTeam:
                if (allDecideOnHit)
                {
                    agentsToDecide.AddRange(agents.Values);
                }
                else
                {
                    Team defendingTeam = (eventData.TeamInvolved == Team.T1) ? Team.T2 : Team.T1;
                    agentsToDecide.AddRange(GetAgentsByTeam(defendingTeam));
                }
                break;
                
            case GameEventType.BallBouncedFloor:
                if (allDecideOnBounce)
                {
                    agentsToDecide.AddRange(agents.Values);
                }
                else
                {
                    Team receivingTeam = GetTeamOnSide(eventData.Position.Value);
                    agentsToDecide.AddRange(GetAgentsByTeam(receivingTeam));
                }
                break;
                
            case GameEventType.BallBouncedWall:
                if (eventData.Position.HasValue)
                {
                    Team teamNearWall = GetTeamOnSide(eventData.Position.Value);
                    agentsToDecide.AddRange(GetAgentsByTeam(teamNearWall));
                }
                break;
                
            case GameEventType.BallCrossedNet:
                if (allDecideOnNetCross)
                {
                    agentsToDecide.AddRange(agents.Values);
                }
                else
                {
                    Team receiverTeam = GetTeamReceivingBall();
                    agentsToDecide.AddRange(GetAgentsByTeam(receiverTeam));
                }
                break;
            
            // EVENTOS DE PROXIMIDAD
            
            case GameEventType.BallEnteredPlayerRange:
                if (eventData.PlayerInvolved.HasValue && agents.ContainsKey(eventData.PlayerInvolved.Value))
                {
                    agentsToDecide.Add(agents[eventData.PlayerInvolved.Value]);
                }
                break;
                
            case GameEventType.BallExitedPlayerRange:
                if (eventData.PlayerInvolved.HasValue && agents.ContainsKey(eventData.PlayerInvolved.Value))
                {
                    agentsToDecide.Add(agents[eventData.PlayerInvolved.Value]);
                }
                break;
            
            // EVENTOS DE ESTADO
            
            case GameEventType.RoleChanged:
                if (eventData.PlayerInvolved.HasValue && agents.ContainsKey(eventData.PlayerInvolved.Value))
                {
                    agentsToDecide.Add(agents[eventData.PlayerInvolved.Value]);
                }
                break;
                
            case GameEventType.PointStarted:
                agentsToDecide.AddRange(agents.Values);
                break;
                
            case GameEventType.ServeExecuted:
                agentsToDecide.AddRange(agents.Values);
                break;
            
            // FALLBACK
            
            case GameEventType.TimeoutFallback:
                agentsToDecide.AddRange(agents.Values);
                break;
        }
        
        return agentsToDecide;
    }
    

    private void RequestAgentDecision(PadelAgentX agent, GameEventData eventData)
    {
        if (agent == null) return;
        if (!agent.useEventBasedDecisions) return;
        if (!lastDecisionTime.ContainsKey(agent.playerId)) return;
        
        float timeSinceLastDecision = Time.time - lastDecisionTime[agent.playerId];
        
        if (timeSinceLastDecision < minDecisionInterval)
        {
            return;
        }
        
        if (environmentController != null && environmentController.EnableTrainingRunLogger && TrainingRunLogger.IsInitialized)
        {
            Vector3 playerPos = agent.transform.localPosition;
            Vector3 ballPos = ballController != null ? ballController.GetBallLocalPosition() : Vector3.zero;

            TrainingRunLogger.LogDecision(string.Join(",",
                TrainingRunLogger.CsvEscape(TrainingRunLogger.RunId),
                TrainingRunLogger.CsvEscape(DateTime.UtcNow.ToString("o")),
                TrainingRunLogger.I(environmentController.environmentId),
                TrainingRunLogger.I(environmentController.GetCurrentEpisodeIndex()),
                TrainingRunLogger.CsvEscape(agent.playerId.ToString()),
                TrainingRunLogger.CsvEscape(eventData.EventType.ToString()),
                TrainingRunLogger.F(timeSinceLastDecision),
                TrainingRunLogger.F(playerPos.x),
                TrainingRunLogger.F(playerPos.z),
                TrainingRunLogger.F(ballPos.x),
                TrainingRunLogger.F(ballPos.y),
                TrainingRunLogger.F(ballPos.z)
            ));
        }
        lastDecisionTime[agent.playerId] = Time.time;
        TotalDecisionsRequested++;
        
        agent.SetCurrentEvent(eventData);
        agent.RequestDecision();
    }
    
    // UTILIDADES
    
    private List<PadelAgentX> GetAgentsByTeam(Team team)
    {
        List<PadelAgentX> teamAgents = new List<PadelAgentX>();
        foreach (var agent in agents.Values)
        {
            if (agent != null && agent.team == team)
            {
                teamAgents.Add(agent);
            }
        }
        return teamAgents;
    }
    
    private Team GetTeamOnSide(Vector3 position)
    {
        return position.z < 0 ? Team.T1 : Team.T2;
    }
    
    private Team GetTeamReceivingBall()
    {
        if (ballController == null) return Team.T1;
        
        Vector3 ballPos = ballController.GetBallLocalPosition();
        return ballPos.z > 0 ? Team.T2 : Team.T1;
    }
    
    public GameEventData[] GetRecentEvents()
    {
        return recentEvents.ToArray();
    }
    public GameEventData GetLastEventOfType(GameEventType type)
    {
        GameEventData[] events = recentEvents.ToArray();
        for (int i = events.Length - 1; i >= 0; i--)
        {
            if (events[i].EventType == type)
            {
                return events[i];
            }
        }
        return null;
    }
    public GameEventData GetLastEvent()
    {
        if (recentEvents.Count == 0) return null;
        GameEventData[] events = recentEvents.ToArray();
        return events[events.Length - 1];
    }
}
