using System.Collections.Generic;
using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Sensors;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;

/// Agente de pádel con soporte para decisiones basadas en eventos.
/// 
/// CAMBIOS RESPECTO A LA VERSIÓN ORIGINAL:
/// - Añadido sistema de eventos (SetCurrentEvent, currentEvent)
/// - Observaciones extendidas con contexto del evento (+8 obs)
/// - Movimiento continuo entre eventos (FixedUpdate)
/// 
/// MODIFICACIONES:
/// - RecordDecision() en OnActionReceived()
/// - UpdatePlayerPosition() en MoveAgent() y ExecuteContinuousMovement()
/// 
/// CONFIGURACIÓN:
/// - useEventBasedDecisions = true: Usa el nuevo sistema (desactivar DecisionRequester)
/// - useEventBasedDecisions = false: Comportamiento legacy (requiere DecisionRequester)
/// 
public class PadelAgentX : Agent
{
    private CharacterController characterController;
    private bool canMove = false;
    private Quaternion initialRotation;

    // VELOCIDAD MAXIMA DEL JUGADOR (bajada a 3 para mejor cobertura)
    public float Maxspeed = 3f;

    [HideInInspector]
    public Team team;
    public PlayerId playerId;

    private BehaviorParameters behaviorParameters;
    public EnvironmentControllerX environmentController;

    // MARCADOR VISUAL DEL AGENTE
    private GameObject mark;
    private Renderer markRenderer;
    private Role role;

    // REFERECIAS A LA BOLA Y OTROS JUGADORES
    public Rigidbody ballRb;
    public BallControllerX ballController;
    public Transform teammateTransform, opponent1Transform, opponent2Transform;

    private bool ballOnRange;

    public Vector3 previousPos;

    // FLAGS OPCIONALES (NO UTILIZADOS)
    public bool speedControl = false;
    public bool heightControl = false;

    
    // NUEVO: Sistema de eventos

    [Header("Event-Based Decision System")]
    [Tooltip("Activar decisiones basadas en eventos (desactivar DecisionRequester si es true)")]
    public bool useEventBasedDecisions = true;

    [Tooltip("Referencia al GameEventManager (opcional, se busca automáticamente)")]
    public GameEventManager eventManager;

    // EVENTO ACTUAL
    private GameEventData currentEvent;

    // ÚLTIMA ACCIÓN
    private ActionBuffers lastActionBuffers;
    private bool hasLastAction = false;

    // ROL ANTERIOR PARA DETECTAR CAMBIOS
    private Role previousRole;
    private bool roleJustChanged = false;

    // INICIALIZACIÓN

    public override void Initialize()
    {
        behaviorParameters = GetComponent<BehaviorParameters>();

        if (ballController == null)
        {
            ballController = GameObject.Find("Ball")?.GetComponent<BallControllerX>();
        }
        if (behaviorParameters != null)
        {
            if (behaviorParameters.TeamId == (int)Team.T1)
            {
                team = Team.T1;
            }
            else
            {
                team = Team.T2;
            }
        }

        characterController = GetComponent<CharacterController>();
        initialRotation = transform.rotation;

        if (eventManager == null && useEventBasedDecisions)
        {
            eventManager = FindObjectOfType<GameEventManager>();
        }
    }

    private void Start()
    {
        transform.rotation = initialRotation;

        mark = transform.Find("Mark")?.gameObject;
        if (mark != null)
        {
            markRenderer = mark.GetComponent<Renderer>();
            if (markRenderer != null)
            {
                markRenderer.enabled = false;
            }
        }

        role = Role.Opponent;
        previousRole = Role.Opponent;
        ballOnRange = false;
        canMove = false;
    }

    private void Update()
    {
        if (canMove && role != previousRole)
        {
            roleJustChanged = true;

            if (eventManager != null && useEventBasedDecisions)
            {
                var eventData = new GameEventData(GameEventType.RoleChanged)
                {
                    PlayerInvolved = playerId,
                    NewRole = role,
                    OldRole = previousRole
                };
                eventManager.TriggerEvent(eventData);
            }

            previousRole = role;
        }
    }

    // SISTEMA DE EVENTOS: Métodos públicos

    public void SetCurrentEvent(GameEventData eventData)
    {
        currentEvent = eventData;
    }


    public GameEventData GetCurrentEvent()
    {
        return currentEvent;
    }

    // OBSERVACIONES (17 o 25 valores según modo)

    public override void CollectObservations(VectorSensor sensor)
    {
        float teamSign = (team == Team.T1) ? 1f : -1f;

        
        // Observaciones originales (17 valores) MANTENEMOS PARA COMPATIBILIDAD
        

        var observations = new List<float>();

        // POSICION LOCAL DE LA PELOTA
        Vector3 ballLocal = ballRb.transform.localPosition;
        observations.Add(teamSign * ballLocal.x);
        observations.Add(ballLocal.y);
        observations.Add(teamSign * ballLocal.z);

        // VELOCIDAD DE LA PELOTA
        Vector3 vel = ballRb.velocity;
        observations.Add(teamSign * vel.x);
        observations.Add(vel.y);
        observations.Add(teamSign * vel.z);

        // POSICIÓN PROPIA
        Vector3 selfLocal = transform.localPosition;
        observations.Add(teamSign * selfLocal.x);
        observations.Add(teamSign * selfLocal.z);

        // POSICIÓN DEL COMPAÑERO
        if (teammateTransform != null)
        {
            Vector3 mateLocal = teammateTransform.localPosition;
            observations.Add(teamSign * mateLocal.x);
            observations.Add(teamSign * mateLocal.z);
        }
        else
        {
            observations.Add(0f);
            observations.Add(0f);
        }

        // POSICIÓN DE LOS OPONENTES
        if (opponent1Transform != null)
        {
            Vector3 op1 = opponent1Transform.localPosition;
            observations.Add(teamSign * op1.x);
            observations.Add(teamSign * op1.z);
        }
        else
        {
            observations.Add(0f);
            observations.Add(0f);
        }

        if (opponent2Transform != null)
        {
            Vector3 op2 = opponent2Transform.localPosition;
            observations.Add(teamSign * op2.x);
            observations.Add(teamSign * op2.z);
        }
        else
        {
            observations.Add(0f);
            observations.Add(0f);
        }

        // ROL ACTUAL DEL JUGADOR
        observations.Add((float)role);

        // Flag: ¿podemos golpear la bola ahora mismo?
        bool hittable =
            ballOnRange &&
            ballRb.transform.localPosition.y > 0.25f &&
            environmentController.GetLastHitByTeam() != team &&
            !environmentController.BallIsLocked();

        observations.Add(hittable ? 1f : 0f);

        // TIPO DE EFECTO DE LA BOLA
        observations.Add((int)ballController.efecto);

        foreach (float value in observations)
        {
            sensor.AddObservation(value);
        }

        
        // NUEVAS OBSERVACIONES: Contexto del Evento (8 valores)
        
        // CAMBIO PARA COMPATIBILIDAD CON v1:
        // - Si useEventBasedDecisions == false -> NO añadimos estas 8 obs (TOTAL = 17).
        // - Si useEventBasedDecisions == true  -> añadimos 8 obs (TOTAL = 25).
        

        if (useEventBasedDecisions)
        {
            if (currentEvent != null)
            {
                // TIPO DE EVENTO 
                sensor.AddObservation((float)currentEvent.EventType / 10f);

                // TIEMPO DESDE EL EVENTO
                float timeSinceEvent = Time.time - currentEvent.Timestamp;
                sensor.AddObservation(Mathf.Clamp01(timeSinceEvent * 2f));

                // ¿EL EVENTO ME INVOLUCRA A MI EQUIPO?
                bool involvesMyTeam = currentEvent.TeamInvolved.HasValue &&
                                      currentEvent.TeamInvolved.Value == team;
                sensor.AddObservation(involvesMyTeam ? 1f : 0f);

                // ¿EL EVENTO ME INVOLUCRA A MI? 
                bool involvesMe = currentEvent.PlayerInvolved.HasValue &&
                                  currentEvent.PlayerInvolved.Value == playerId;
                sensor.AddObservation(involvesMe ? 1f : 0f);

                // POSICIÓN ASOCIADA AL EVENTO 
                if (currentEvent.Position.HasValue)
                {
                    sensor.AddObservation(teamSign * currentEvent.Position.Value.x / 5f);
                    sensor.AddObservation(teamSign * currentEvent.Position.Value.z / 10f);
                }
                else
                {
                    sensor.AddObservation(0f);
                    sensor.AddObservation(0f);
                }

                // NUMERO DE REBOTES DE LA BOLA 
                sensor.AddObservation(currentEvent.BounceCount.HasValue ?
                                      currentEvent.BounceCount.Value / 3f : 0f);

                // CAMBIO DE ROL RECIENTE
                sensor.AddObservation(roleJustChanged ? 1f : 0f);
                roleJustChanged = false;
            }
            else
            {
                for (int i = 0; i < 8; i++)
                {
                    sensor.AddObservation(0f);
                }
            }

            // TOTAL en modo event-based: 17 + 8 = 25 observaciones
        }
    }

    
    // MANEJO DE ACCIONES
    

    public override void OnActionReceived(ActionBuffers actionBuffers)
    {
        lastActionBuffers = actionBuffers;
        hasLastAction = true;

        // NUEVO: Registrar que este agente ha tomado una decisión
        // 
        if (environmentController != null)
        {
            TrainingRunLogger.RecordDecision(environmentController.environmentId, playerId);
        }

        if (canMove)
        {
            MoveAgent(actionBuffers.DiscreteActions, actionBuffers.ContinuousActions);
        }

        // Reward densa por acercarse a la bola SOLO si eres Receiver
        if (role == Role.Receiver && ballRb != null && environmentController != null)
        {
            float teamSign = (team == Team.T1) ? 1f : -1f;
            Vector3 ballPos = ballRb.transform.localPosition;

            bool ballOnMySide = (teamSign * ballPos.z < 0f);

            if (ballOnMySide)
            {
                Vector3 myPos = transform.localPosition;
                Vector3 myXZ = new Vector3(myPos.x, 0f, myPos.z);
                Vector3 ballXZ = new Vector3(ballPos.x, 0f, ballPos.z);
                float distToBall = Vector3.Distance(myXZ, ballXZ);

                float maxDist = 10f;
                float baseReward = Mathf.Clamp01(1f - distToBall / maxDist) * 0.02f;
            // APLICACIÓN DE MULTIPLICADOR GLOBAL
                float multiplier = environmentController.GetKeyPositionRewardMultiplier();
                float closeReward = baseReward * multiplier;

                AddReward(closeReward);
                environmentController.TrackTeamReward(team, RewardCategory.ReceiverProximity, closeReward);
                environmentController.TrackReceiverDistance(distToBall);
            }
        }

        environmentController.CalculateKeyPositionsRelatedRewards(this);

        // Limpiar evento después de procesarlo
        currentEvent = null;
    }


    public void MoveAgent(ActionSegment<int> discreteActions, ActionSegment<float> continuousActions)
    {
        // Discrete branches:
        // 0: targetX (posición de destino en X)
        // 1: targetZ (posición de destino en Z)
        // 2: xGrid (grid de golpe)
        // 3: zGrid (grid de golpe)
        // 4: hitType (tipo de golpe)        
        int targetX = discreteActions[0];
        int targetZ = discreteActions[1];
        int xGrid = discreteActions[2];
        int zGrid = discreteActions[3];
        int hitType = discreteActions[4];

        float xTarget = -2f * (10f / 6f) + (10f / 6f) * targetX;
        float zTarget = -((10f / 6f) + (10f / 6f) * targetZ);
        // AJUSTE SEGÚN EQUIPO

        if (team == Team.T2)
        {
            xTarget *= -1f;
            zTarget *= -1f;
        }

        float ballTargetX = -2f * (10f / 6f) + (10f / 6f) * xGrid;
        float ballTargetZ = (10f / 6f * 5f) - (10f / 6f) * zGrid;

        if (team == Team.T2)
        {
            ballTargetX *= -1f;
            ballTargetZ *= -1f;
        }


        // NUEVO: Snapshot para logging de la acción (antes de mover)
        Vector3 playerPosAtDecision = transform.localPosition;
        playerPosAtDecision.y = 0f;
        Vector3 ballPosAtDecision = ballRb != null ? ballRb.transform.localPosition : Vector3.zero;
        bool ballOnRangeAtDecision = ballOnRange;
        Role roleAtDecision = role;

        Vector3 targetPos = new Vector3(xTarget, 0f, zTarget);
        Vector3 posPlayer = transform.localPosition;
        posPlayer.y = 0f;

        Vector3 direction = targetPos - posPlayer;
        float magnitude = direction.magnitude;
        if (magnitude > 0.001f)
        {
            direction /= magnitude;
        }
        direction.y = 0f;

        float speed = Maxspeed;

        // OPCIONAL NO USADO
        if (speedControl && continuousActions.Length > 0)
        {
            float range = continuousActions[0];
            speed = ((range / 2f) + 0.5f) * Maxspeed;

            float baseReward = EnvironmentControllerX.SpeedReward * (1f - speed / Maxspeed);
            if (environmentController != null)
            {
                float multiplier = environmentController.GetKeyPositionRewardMultiplier();
                float reward = baseReward * multiplier;
                AddReward(reward);
                environmentController.TrackTeamReward(team, RewardCategory.Other, reward);
            }
            else
            {
                AddReward(baseReward);
            }
        }

        Vector3 movement = direction * speed;
        characterController.Move(movement * Time.fixedDeltaTime);

        if (characterController.transform.localPosition.y > 0.875f)
        {
            Vector3 newPosition = transform.localPosition;
            newPosition.y = 0.875f;
            transform.localPosition = newPosition;
        }

        // 
        // NUEVO: Actualizar posición para tracking de distancia recorrida
        // 
        if (environmentController != null)
        {
            TrainingRunLogger.UpdatePlayerPosition(
                environmentController.environmentId,
                playerId,
                transform.localPosition,
                role
            );
        }

    // GOLPEAR LA BOLA

        float hitHeight = 0f;
        bool hitBall = true;
        bool executedHit = false;

        switch (hitType)
        {
            case 0:
                hitBall = false;
                break;

            case 1: // Derecha
                if (heightControl && continuousActions.Length > 0)
                {
                    if (speedControl && continuousActions.Length > 1)
                    {
                        hitHeight = Mathf.Clamp(continuousActions[1], 1.25f, 4f);
                    }
                    else
                    {
                        hitHeight = Mathf.Clamp(continuousActions[0], 1.25f, 4f);
                    }
                }
                else
                {
                    hitHeight = 1.5f;
                }
                break;

            case 2: // Slice
                if (heightControl && continuousActions.Length > 0)
                {
                    if (speedControl && continuousActions.Length > 1)
                    {
                        hitHeight = Mathf.Clamp(continuousActions[1], 1.25f, 4f);
                    }
                    else
                    {
                        hitHeight = Mathf.Clamp(continuousActions[0], 1.25f, 4f);
                    }
                }
                else
                {
                    hitHeight = 1.0f;
                }
                break;

            case 3: // Topspin
                if (heightControl && continuousActions.Length > 0)
                {
                    if (speedControl && continuousActions.Length > 1)
                    {
                        hitHeight = Mathf.Clamp(continuousActions[1], 1.25f, 4f);
                    }
                    else
                    {
                        hitHeight = Mathf.Clamp(continuousActions[0], 1.25f, 4f);
                    }
                }
                else
                {
                    hitHeight = 2f;
                }
                break;

            case 4: // Globo
                hitHeight = 4f;
                break;

            case 5: // Remate
                hitHeight = -1f;
                if (ballRb.transform.localPosition.y < 1.5f)
                {
                    hitBall = false;
                }
                break;
        }

        if (hitBall)
        {
            Vector3 hitForce = environmentController.CalculateForce(team, hitHeight, xGrid, zGrid, hitType);

            bool canHitNow =
                ballOnRange &&
                ballRb.transform.localPosition.y > 0.25f &&
                environmentController.GetLastHitByTeam() != team &&
                !environmentController.BallIsLocked() &&
                !environmentController.PointJustGiven();

            if (canHitNow)
            {
                
                // NUEVO: Log de hit_types.csv
                
                if (environmentController != null && environmentController.EnableTrainingRunLogger && TrainingRunLogger.IsInitialized)
                {
                    Vector3 bpos = ballRb != null ? ballRb.transform.localPosition : Vector3.zero;
                    TrainingRunLogger.LogHitType(string.Join(",",
                        TrainingRunLogger.CsvEscape(TrainingRunLogger.RunId),
                        TrainingRunLogger.CsvEscape(System.DateTime.UtcNow.ToString("o")),
                        TrainingRunLogger.I(environmentController.environmentId),
                        TrainingRunLogger.I(environmentController.GetCurrentEpisodeIndex()),
                        TrainingRunLogger.CsvEscape(team.ToString()),
                        TrainingRunLogger.CsvEscape(playerId.ToString()),
                        TrainingRunLogger.I(hitType),
                        TrainingRunLogger.CsvEscape(TrainingRunLogger.HitTypeName(hitType)),
                        TrainingRunLogger.F(bpos.x),
                        TrainingRunLogger.F(bpos.y),
                        TrainingRunLogger.F(bpos.z),
                        TrainingRunLogger.F(ballTargetX),
                        TrainingRunLogger.F(ballTargetZ)
                    ));
                }

                environmentController.AddTeamRewards(team, EnvironmentControllerX.HittingBallReward, RewardCategory.Hitting);
                environmentController.HitBall(team, hitForce, hitType, playerId);
                executedHit = true;
            }
        }

        
        // NUEVO: Log de actions.csv (una fila por decisión)
        
        if (environmentController != null && environmentController.EnableTrainingRunLogger && TrainingRunLogger.IsInitialized)
        {
            string actionTypeStr;
            if (hitType == 0) actionTypeStr = "move";
            else if (!hitBall) actionTypeStr = "no_hit";
            else if (executedHit) actionTypeStr = "hit";
            else actionTypeStr = "hit_blocked";

            TrainingRunLogger.LogAction(string.Join(",",
                TrainingRunLogger.CsvEscape(TrainingRunLogger.RunId),
                TrainingRunLogger.CsvEscape(System.DateTime.UtcNow.ToString("o")),
                TrainingRunLogger.I(environmentController.environmentId),
                TrainingRunLogger.I(environmentController.GetCurrentEpisodeIndex()),
                TrainingRunLogger.CsvEscape(playerId.ToString()),
                TrainingRunLogger.CsvEscape(actionTypeStr),
                TrainingRunLogger.I(hitType),
                TrainingRunLogger.F(xTarget),
                TrainingRunLogger.F(zTarget),
                TrainingRunLogger.F(ballTargetX),
                TrainingRunLogger.F(ballTargetZ),
                TrainingRunLogger.F(playerPosAtDecision.x),
                TrainingRunLogger.F(playerPosAtDecision.z),
                TrainingRunLogger.F(ballPosAtDecision.x),
                TrainingRunLogger.F(ballPosAtDecision.y),
                TrainingRunLogger.F(ballPosAtDecision.z),
                TrainingRunLogger.CsvEscape(roleAtDecision.ToString()),
                TrainingRunLogger.I(ballOnRangeAtDecision ? 1 : 0)
            ));
        }
    }

    
    private void FixedUpdate()
    {
        // Solo ejecutar en modo event-based Y si podemos movernos
        if (!useEventBasedDecisions) return;
        if (!canMove) return;
        if (!hasLastAction) return;

        ExecuteContinuousMovement(lastActionBuffers.DiscreteActions);
    }

    private void ExecuteContinuousMovement(ActionSegment<int> discreteActions)
    {
        int targetX = discreteActions[0];
        int targetZ = discreteActions[1];

        float xTarget = -2f * (10f / 6f) + (10f / 6f) * targetX;
        float zTarget = -((10f / 6f) + (10f / 6f) * targetZ);

        if (team == Team.T2)
        {
            xTarget *= -1f;
            zTarget *= -1f;
        }

        Vector3 targetPos = new Vector3(xTarget, 0f, zTarget);
        Vector3 posPlayer = transform.localPosition;
        posPlayer.y = 0f;

        Vector3 direction = targetPos - posPlayer;
        float magnitude = direction.magnitude;
        if (magnitude > 0.001f)
        {
            direction /= magnitude;
        }
        direction.y = 0f;

        Vector3 movement = direction * Maxspeed;
        characterController.Move(movement * Time.fixedDeltaTime);

        if (characterController.transform.localPosition.y > 0.875f)
        {
            Vector3 newPosition = transform.localPosition;
            newPosition.y = 0.875f;
            transform.localPosition = newPosition;
        }

         
        // NUEVO: Actualizar posición para tracking de distancia recorrida
         
        if (environmentController != null)
        {
            TrainingRunLogger.UpdatePlayerPosition(
                environmentController.environmentId,
                playerId,
                transform.localPosition,
                role
            );
        }
    }


    public override void OnEpisodeBegin()
    {
        // Al empezar episodio, el entorno se resetea desde EnvironmentController.
        canMove = false;
        transform.rotation = initialRotation;
        hasLastAction = false;
        currentEvent = null;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Ball") && canMove)
        {
            ballOnRange = true;

            if (eventManager != null && useEventBasedDecisions)
            {
                var eventData = new GameEventData(GameEventType.BallEnteredPlayerRange)
                {
                    PlayerInvolved = playerId,
                    Position = other.transform.localPosition
                };
                eventManager.TriggerEvent(eventData);
            }
        }
    }

    private void OnTriggerExit(Collider other)
    {
        if (other.CompareTag("Ball"))
        {
            ballOnRange = false;

            if (eventManager != null && useEventBasedDecisions && canMove)
            {
                var eventData = new GameEventData(GameEventType.BallExitedPlayerRange)
                {
                    PlayerInvolved = playerId
                };
                eventManager.TriggerEvent(eventData);
            }
        }
    }

    
     // UTILIDADES PÚBLICAS

    public void StartMoving()
    {
        canMove = true;
    }

    public void StopMoving()
    {
        canMove = false;
    }

    public void SetMarkMaterial(Material material)
    {
        if (markRenderer != null)
        {
            markRenderer.material = material;
        }
    }

    public void SetMarkRendererEnabled(bool enabled)
    {
        if (markRenderer != null)
        {
            markRenderer.enabled = enabled;
        }
    }

    public float GetSpeed()
    {
        return Maxspeed;
    }

    public void AssignRole(Role newRole)
    {
        role = newRole;
    }

    public Role GetRole()
    {
        return role;
    }
}
