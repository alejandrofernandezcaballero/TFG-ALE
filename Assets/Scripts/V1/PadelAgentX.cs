using System.Collections.Generic;
using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Sensors;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;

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


    public override void Initialize()
    {
        behaviorParameters = GetComponent<BehaviorParameters>();
        ballController = GameObject.Find("Ball").GetComponent<BallControllerX>();

        if (behaviorParameters.TeamId == (int)Team.T1)
        {
            team = Team.T1;
        }
        else
        {
            team = Team.T2;
        }

        characterController = GetComponent<CharacterController>();
        initialRotation = transform.rotation;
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
        ballOnRange = false;
        canMove = false;
    }

    private void Update()
    {

    }

    //OBSERVACIONES
    public override void CollectObservations(VectorSensor sensor)
    {
        float teamSign = (team == Team.T1) ? 1f : -1f;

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
    }

    // ACCIONES
    public override void OnActionReceived(ActionBuffers actionBuffers)
    {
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
        // GOLPEAR LA BOLA
        float hitHeight = 0f;
        bool hitBall = true;

        switch (hitType)
        {
            // 0: no golpear
            case 0:
                hitBall = false;
                break;

            // 1: Derecha
            case 1:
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

            // 2: Slice
            case 2:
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

            // 3: Top spin
            case 3:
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

            // 4: Globo
            case 4:
                hitHeight = 4f;
                break;

            // 5: Remate
            case 5:
                hitHeight = -1f; // se usa como indicador especial dentro de CalculateForce
                // No permitir remate si la bola está demasiado baja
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
                environmentController.AddTeamRewards(team, EnvironmentControllerX.HittingBallReward, RewardCategory.Hitting);
                environmentController.HitBall(team, hitForce, hitType, playerId);
            }
        }
    }

    // CICLO DE EPISODIO
    public override void OnEpisodeBegin()
    {
        // Al empezar episodio, el entorno se resetea desde EnvironmentController.
        canMove = false;
        transform.rotation = initialRotation;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Ball") && canMove)
        {
            ballOnRange = true;
        }
    }

    private void OnTriggerExit(Collider other)
    {
        if (other.CompareTag("Ball"))
        {
            ballOnRange = false;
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
