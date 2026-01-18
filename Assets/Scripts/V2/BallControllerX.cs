using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using Unity.VisualScripting;
using UnityEngine;
using static BallControllerX;

public class BallControllerX : MonoBehaviour
{
    // EPISODE COUNTERS (for logging / debugging)
    public int EpisodeHitsT1 { get; private set; } = 0;
    public int EpisodeHitsT2 { get; private set; } = 0;

    public int EpisodeHitsT1_1 { get; private set; } = 0;
    public int EpisodeHitsT1_2 { get; private set; } = 0;
    public int EpisodeHitsT2_1 { get; private set; } = 0;
    public int EpisodeHitsT2_2 { get; private set; } = 0;

    public int EpisodeBounces { get; private set; } = 0;
    public int EpisodeNetHits { get; private set; } = 0;
    public int EpisodeWallHits { get; private set; } = 0;
    public int EpisodeOuts { get; private set; } = 0;

    public void ResetEpisodeCounters()
    {
        EpisodeHitsT1 = EpisodeHitsT2 = 0;
        EpisodeHitsT1_1 = EpisodeHitsT1_2 = 0;
        EpisodeHitsT2_1 = EpisodeHitsT2_2 = 0;

        EpisodeBounces = 0;
        EpisodeNetHits = 0;
        EpisodeWallHits = 0;
        EpisodeOuts = 0;
    }

    // REFERENCIAS 
    public EnvironmentControllerX environmentController;
    
    // NUEVO: Referencia al Event Manager para emitir eventos
    public GameEventManager eventManager;

    // Tipos de efectos que tiene la bola
    public enum Efecto
    {
        Plano,
        Slice,
        Topspin
    }

    public Efecto efecto;             // Efecto actual de la bola
    private int timesBouncedOnFloor;  // Veces que ha botado en el suelo (desde el último golpe)
    private bool isServeBall;         // Indica si el punto está en modo "saque"

    // Control del saque / último golpe
    private bool hasToBounceOnService;      // True si el saque requiere aún el bote previo
    private Team lastHitByTeam;             // Último equipo que golpeó la bola
    private PlayerId lastHitByPlayerId;     // Último jugador que golpeó la bola (solo log)
    private PlayerId serverPlayerId;        // Jugador que saca (solo log)
    private Side serverSide;                // Lado desde el que se hizo el saque actual
    private bool bouncedFloor, bouncedWall; // Flags de si ha rebotado en suelo / pared en este frame
    private Vector3 bouncingPosition;       // Posición del último rebote

    // VELOCIDADES, FÍSICA Y POSICIÓN

    private Vector3 initialPosition;   // Posición base usada para colocar la bola en saques
    // ballRb ahora es público para acceso desde EnvironmentControllerX
    public Rigidbody ballRb;          

    // Coeficientes de restitución para los distintos tipos de impacto
    public float CoefficientRestitution_Floor = 0.7f;
    public float CoefficientRestitution_Wall = 0.5f;
    public float CoefficientRestitution_Slice = 0.65f;
    public float CoefficientRestitution_Topspin = 0.85f;

    // Gravedad para el slice
    public float gravity_slice = -6.5f;

    private float tiempoAcumulado = 0f;
    private bool Gravity;                    // Si se está aplicando gravedad en la simulación manual
    [SerializeField] private Vector3 recive_force_Position; // Posición desde donde se lanzó la fuerza actual
    [SerializeField] private float xTarget, zTarget;        // Objetivo X/Z de la trayectoria (para debug)
    [SerializeField] private Vector3 velocityTraject;       // Velocidad "teórica" de la trayectoria
    [SerializeField] private Vector3 velocityNow;           // Velocidad actual usada en la simulación

    // GEOMETRÍA DE LA PISTA

    public Vector3 centerField;      // Centro de la pista (se coge de "Net" de Unity)
    public float radiusBall = 0.25f; // Radio aproximado de la bola

    private float netHeight = 1f;    // Altura de la red

    // Referencias a los 4 jugadores para el cálculo de colisiones manuales
    public Transform T1_1, T1_2, T2_1, T2_2;

    // Límites de la pista 
    private float limX_neg;
    private float limX_pos;
    private float limZ_neg;
    private float limZ_pos;
    private float heightPlayer = 1.75f;
    private float PlayerRadio = 0.4f;

    // TRAIL Y DEBUG VISUAL

    private TrailRenderer trailRenderer;
    Color _orange = new Color(1.0f, 0.64f, 0.0f); // Color para el equipo T1
    Color _purple = new Color(0.5f, 0.0f, 0.5f);  // Color para el equipo T2

    public TextMeshProUGUI BallInfoText; // Texto para mostrar info de la bola en pantalla

    
    // FLAGS DE CONTROL DE ESTADO GLOBAL

    private float timesBallHit = 0;      // Veces que la bola ha sido golpeada en el punto actual
    private bool ballIsLocked = false;  // True mientras se "bloquea" la bola para evitar hits simultáneos
    private bool pointJustGiven = false;// True durante la ventana en la que se ha dado un punto pero aún no se ha ejecutado GivePoint
    private bool checkLocked = false;   // Flag para evitar que CheckCollision procese múltiples veces la misma colisión
    private bool trajectCalc;           // True si se está simulando la trayectoria (modo fantasma / balístico)

    public float GetTimesBallHit()
    {
        return timesBallHit;
    }

    void DisplayBallInfo()
    {
        if (environmentController.environmentId != 0) return;
        if (environmentController.DebugMode)
        {
            BallInfoText.text = $"[Ball Info]\n" +
            $"LastHitBy: {lastHitByTeam}\n" +
            $"TimesBounced: {timesBouncedOnFloor}\n" +
            $"LastBouncingPos: {bouncingPosition}\n" +
            $"TimesBallHit: {timesBallHit}";
        }
        else
        {
            BallInfoText.text = "";
        }
    }

    // INICIALIZACIÓN

    void Start()
    {
        centerField = GameObject.Find("Net").transform.localPosition;

        limX_neg = centerField.x - 5f;
        limX_pos = centerField.x + 5f;
        limZ_neg = centerField.z - 10f;
        limZ_pos = centerField.z + 10f;

        ballRb = GetComponent<Rigidbody>();


        if (ballRb != null)
        {
            ballRb.isKinematic = false;
            ballRb.useGravity = false;
        }

        hasToBounceOnService = false;
        bouncedFloor = false;
        bouncedWall = false;
        timesBouncedOnFloor = 0;
        Gravity = false;
        trajectCalc = false;

        trailRenderer = GetComponent<TrailRenderer>();

        initialPosition = new Vector3(2.5f, 1, -7);
        recive_force_Position = new Vector3(2.5f, 1, -7);
    }

    private float hitTimeMargin = 0;
    private float pointTimeMargin = 0;

    private void FixedUpdate()
    {
        if (ballIsLocked)
        {
            hitTimeMargin += Time.fixedDeltaTime;
            if (hitTimeMargin > 0.1)
            {
                ballIsLocked = false;
                hitTimeMargin = 0;
            }
        }

        if (trajectCalc)
        {
            CheckCollision();

            tiempoAcumulado += Time.fixedDeltaTime;

            velocityNow.x = velocityTraject.x;
            velocityNow.z = velocityTraject.z;

            float Y;

            if (Gravity)
            {
                if (efecto == Efecto.Slice)
                {
                    velocityNow.y = velocityTraject.y + gravity_slice * tiempoAcumulado;
                    Y = recive_force_Position.y + velocityTraject.y * tiempoAcumulado +
                        0.5f * gravity_slice * Mathf.Pow(tiempoAcumulado, 2);
                }
                else
                {
                    velocityNow.y = velocityTraject.y + Physics.gravity.y * tiempoAcumulado;
                    Y = recive_force_Position.y + velocityTraject.y * tiempoAcumulado +
                        0.5f * Physics.gravity.y * Mathf.Pow(tiempoAcumulado, 2);
                }
            }
            else
            {
                velocityNow.y = velocityTraject.y;
                Y = recive_force_Position.y + velocityTraject.y;
            }

            float X = recive_force_Position.x + velocityTraject.x * tiempoAcumulado;
            float Z = recive_force_Position.z + velocityTraject.z * tiempoAcumulado;

            ballRb.transform.localPosition = new Vector3(X, Y, Z);
            
            // NUEVO: Registrar velocidad de la bola para promedio
            
            if (environmentController != null && TrainingRunLogger.IsInitialized)
            {
                float speed = velocityNow.magnitude;
                if (speed > 0.1f)
                {
                    TrainingRunLogger.RecordBallSpeed(environmentController.environmentId, speed);
                }
            }
        }

        if (pointJustGiven)
        {
            pointTimeMargin += Time.fixedDeltaTime;
            if (pointTimeMargin > 0.1)
            {
                environmentController.GivePoint(pendingRewardTeam, pendingReason, pendingDebugMessage);
                pointJustGiven = false;
                pointTimeMargin = 0;
            }
        }
    }
    
    // LÓGICA DE PUNTOS Y REBOTES EN TIEMPO REAL (Update)
    void Update()
    {
        if (transform.localPosition.y < -1)
        {
            EpisodeOuts += 1;

            if (environmentController != null && environmentController.LogEvents && TrainingRunLogger.IsInitialized)
            {
                Vector3 p = ballRb != null ? ballRb.transform.localPosition : Vector3.zero;
                Vector3 v = ballRb != null ? ballRb.velocity : Vector3.zero;
                TrainingRunLogger.LogEvent(string.Join(",",
                    TrainingRunLogger.CsvEscape(TrainingRunLogger.RunId),
                    TrainingRunLogger.CsvEscape(DateTime.UtcNow.ToString("o")),
                    TrainingRunLogger.I(environmentController.environmentId),
                    TrainingRunLogger.I(environmentController.GetCurrentEpisodeIndex()),
                    TrainingRunLogger.CsvEscape("out"),
                    TrainingRunLogger.CsvEscape(lastHitByTeam.ToString()),
                    TrainingRunLogger.CsvEscape(""),
                    TrainingRunLogger.CsvEscape(""),
                    TrainingRunLogger.F(p.x),
                    TrainingRunLogger.F(p.y),
                    TrainingRunLogger.F(p.z),
                    TrainingRunLogger.F(v.x),
                    TrainingRunLogger.F(v.y),
                    TrainingRunLogger.F(v.z)
                ));
            }

            GivePointToOpponent(PointEndReason.Out, $"Giving point to {OtherTeam(lastHitByTeam)} because the ball went outside");
            return;
        }

        if (bouncedFloor)
        {
            bouncedFloor = false;
            timesBouncedOnFloor += 1;
            EpisodeBounces += 1;

            if (environmentController != null && environmentController.LogEvents && TrainingRunLogger.IsInitialized)
            {
                Vector3 p = bouncingPosition;
                Vector3 v = ballRb != null ? ballRb.velocity : Vector3.zero;
                TrainingRunLogger.LogEvent(string.Join(",",
                    TrainingRunLogger.CsvEscape(TrainingRunLogger.RunId),
                    TrainingRunLogger.CsvEscape(DateTime.UtcNow.ToString("o")),
                    TrainingRunLogger.I(environmentController.environmentId),
                    TrainingRunLogger.I(environmentController.GetCurrentEpisodeIndex()),
                    TrainingRunLogger.CsvEscape("bounce"),
                    TrainingRunLogger.CsvEscape(""),
                    TrainingRunLogger.CsvEscape(""),
                    TrainingRunLogger.CsvEscape("floor"),
                    TrainingRunLogger.F(p.x),
                    TrainingRunLogger.F(p.y),
                    TrainingRunLogger.F(p.z),
                    TrainingRunLogger.F(v.x),
                    TrainingRunLogger.F(v.y),
                    TrainingRunLogger.F(v.z)
                ));
            }

            
            // NUEVO: Emitir evento de bote en suelo
            
            if (eventManager != null)
            {
                var eventData = new GameEventData(GameEventType.BallBouncedFloor)
                {
                    Position = bouncingPosition,
                    BounceCount = timesBouncedOnFloor
                };
                eventManager.TriggerEvent(eventData);
            }

            if (timesBouncedOnFloor > 1)
            {
                GivePointToSelf(PointEndReason.DoubleBounce, $"Giving point to {lastHitByTeam} because the ball bounced twice");
                return;
            }

            if (isServeBall && timesBouncedOnFloor == 1)
            {
                if (lastHitByTeam == Team.T1)
                {
                    if (serverSide == Side.Right && !IsOnT2RightSide(bouncingPosition))
                    {
                        GivePointToOpponent(PointEndReason.ServeFaultNoBounce, "Giving point to T2 because T1 is serving from right and ball didn't bounce on T2 right");
                        return;
                    }
                    else if (serverSide == Side.Left && !IsOnT2LeftSide(bouncingPosition))
                    {
                        GivePointToOpponent(PointEndReason.ServeFaultNoBounce, "Giving point to T2 because T1 is serving from left and ball didn't bounce on T2 left");
                        return;
                    }
                }
                else if (lastHitByTeam == Team.T2)
                {
                    if (serverSide == Side.Right && !IsOnT1RightSide(bouncingPosition))
                    {
                        GivePointToOpponent(PointEndReason.ServeFaultNoBounce, "Giving point to T1 because T2 is serving from right and ball didn't bounce on T1 right");
                        return;
                    }
                    else if (serverSide == Side.Left && !IsOnT1LeftSide(bouncingPosition))
                    {
                        GivePointToOpponent(PointEndReason.ServeFaultNoBounce, "Giving point to T1 because T2 is serving from left and ball didn't bounce on T1 left");
                        return;
                    }
                }
            }
            else if (timesBouncedOnFloor == 1)
            {
                if (lastHitByTeam == Team.T1 && IsOnT1Side(bouncingPosition))
                {
                    GivePointToOpponent(PointEndReason.FirstBounceOwnSide, $"Giving point to {OtherTeam(lastHitByTeam)} because first bounce was in own side");
                    return;
                }
                else if (lastHitByTeam == Team.T2 && IsOnT2Side(bouncingPosition))
                {
                    GivePointToOpponent(PointEndReason.FirstBounceOwnSide, $"Giving point to {OtherTeam(lastHitByTeam)} because first bounce was in own side");
                    return;
                }
            }
        }

        if (bouncedWall)
        {
            bouncedWall = false;
            EpisodeWallHits += 1;

            if (environmentController != null && environmentController.LogEvents && TrainingRunLogger.IsInitialized)
            {
                Vector3 p = bouncingPosition;
                Vector3 v = ballRb != null ? ballRb.velocity : Vector3.zero;
                TrainingRunLogger.LogEvent(string.Join(",",
                    TrainingRunLogger.CsvEscape(TrainingRunLogger.RunId),
                    TrainingRunLogger.CsvEscape(DateTime.UtcNow.ToString("o")),
                    TrainingRunLogger.I(environmentController.environmentId),
                    TrainingRunLogger.I(environmentController.GetCurrentEpisodeIndex()),
                    TrainingRunLogger.CsvEscape("wall"),
                    TrainingRunLogger.CsvEscape(""),
                    TrainingRunLogger.CsvEscape(""),
                    TrainingRunLogger.CsvEscape(""),
                    TrainingRunLogger.F(p.x),
                    TrainingRunLogger.F(p.y),
                    TrainingRunLogger.F(p.z),
                    TrainingRunLogger.F(v.x),
                    TrainingRunLogger.F(v.y),
                    TrainingRunLogger.F(v.z)
                ));
            }

            
            // NUEVO: Emitir evento de bote en pared
            
            if (eventManager != null)
            {
                var eventData = new GameEventData(GameEventType.BallBouncedWall)
                {
                    Position = bouncingPosition
                };
                eventManager.TriggerEvent(eventData);
            }

            if (timesBouncedOnFloor == 0)
            {
                if ((lastHitByTeam == Team.T1 && !IsOnT1Side(bouncingPosition)) ||
                    (lastHitByTeam == Team.T2 && !IsOnT2Side(bouncingPosition)))
                {
                    GivePointToOpponent(PointEndReason.WallBeforeFloor, $"Giving point to {OtherTeam(lastHitByTeam)} because ball hit the wall before bouncing on the ground");
                    return;
                }
            }
            else if (timesBouncedOnFloor == 1 && isServeBall && BouncedOnMesh(bouncingPosition))
            {
                GivePointToOpponent(PointEndReason.ServeMeshFault, $"Giving point to {OtherTeam(lastHitByTeam)} because ball hit the mesh on serve ball");
                return;
            }
        }

        DisplayBallInfo();
    }


    private bool IsOnT1Side(Vector3 position)
    {
        float z = position.z;
        return (z < 0 && z >= -10);
    }

    private bool IsOnT1LeftSide(Vector3 position)
    {
        float x = position.x;
        float z = position.z;
        return (z < 0 && z >= -7) && (x < 0 && x >= -5);
    }

    private bool IsOnT1RightSide(Vector3 position)
    {
        float x = position.x;
        float z = position.z;
        return (z < 0 && z >= -7) && (x > 0 && x <= 5);
    }

    private bool IsOnT2Side(Vector3 position)
    {
        float z = position.z;
        return (z > 0 && z <= 10);
    }

    private bool IsOnT2LeftSide(Vector3 position)
    {
        float x = position.x;
        float z = position.z;
        return (z > 0 && z <= 7) && (x > 0 && x <= 5);
    }

    private bool IsOnT2RightSide(Vector3 position)
    {
        float x = position.x;
        float z = position.z;
        return (z > 0 && z <= 7) && (x < 0 && x >= -5);
    }

    private bool BouncedOnMesh(Vector3 position)
    {
        float y = position.y;
        float z = position.z;
        return y > 3 || (z >= -6 && z <= 6);
    }

    
    // DETECCIÓN DE COLISIONES MANUAL
     
    private void CheckCollision()
    {
        Vector3 posBall = ballRb.transform.localPosition;
        Vector3 collisionNormal = new Vector3();
        string tag = "";

        float distanceNet = Vector3.Distance(new Vector3(0, 0, posBall.z), new Vector3(0, 0, centerField.z));
        float distanceT1_1 = Vector2.Distance(new Vector2(posBall.x, posBall.z), new Vector2(T1_1.localPosition.x, T1_1.localPosition.z));
        float distanceT1_2 = Vector2.Distance(new Vector2(posBall.x, posBall.z), new Vector2(T1_2.localPosition.x, T1_2.localPosition.z));
        float distanceT2_1 = Vector2.Distance(new Vector2(posBall.x, posBall.z), new Vector2(T2_1.localPosition.x, T2_1.localPosition.z));
        float distanceT2_2 = Vector2.Distance(new Vector2(posBall.x, posBall.z), new Vector2(T2_2.localPosition.x, T2_2.localPosition.z));

        if (posBall.y <= radiusBall)
        {
            tag = "Floor";
            collisionNormal = new Vector3(0, 1, 0);
        }
        else if (((distanceT1_1 <= (PlayerRadio + radiusBall)) || (distanceT1_2 <= (PlayerRadio + radiusBall))) &&
                 (posBall.y <= heightPlayer + radiusBall))
        {
            tag = "PlayerT1";
        }
        else if (((distanceT2_1 <= (PlayerRadio + radiusBall)) || (distanceT2_2 <= (PlayerRadio + radiusBall))) &&
                 (posBall.y <= heightPlayer + radiusBall))
        {
            tag = "PlayerT2";
        }
        else if (posBall.y <= netHeight && (distanceNet <= radiusBall))
        {
            tag = "Net";
        }
        else if (posBall.x - radiusBall <= limX_neg)
        {
            tag = "Wall";
            collisionNormal = new Vector3(1, 0, 0);
        }
        else if (posBall.x + radiusBall >= limX_pos)
        {
            tag = "Wall";
            collisionNormal = new Vector3(-1, 0, 0);
        }
        else if (posBall.z - radiusBall <= limZ_neg)
        {
            tag = "Wall";
            collisionNormal = new Vector3(0, 0, 1);
        }
        else if (posBall.z + radiusBall >= limZ_pos)
        {
            tag = "Wall";
            collisionNormal = new Vector3(0, 0, -1);
        }
        else
        {
            checkLocked = false;
        }

        if (!checkLocked)
        {
            if (tag == "PlayerT1")
            {
                if (lastHitByTeam == Team.T1)
                {
                    GivePointToOpponent(PointEndReason.PlayerDoubleTouch, $"Giving point to {OtherTeam(lastHitByTeam)} because {lastHitByTeam} hit {lastHitByTeam}");
                    return;
                }
                else
                {
                    GivePointToSelf(PointEndReason.PlayerTouchOpponent, $"Giving point to {lastHitByTeam} because {lastHitByTeam} hit {OtherTeam(lastHitByTeam)}");
                    return;
                }
            }
            else if (tag == "PlayerT2")
            {
                if (lastHitByTeam == Team.T2)
                {
                    GivePointToOpponent(PointEndReason.PlayerDoubleTouch, $"Giving point to {OtherTeam(lastHitByTeam)} because {lastHitByTeam} hit {lastHitByTeam}");
                    return;
                }
                else
                {
                    GivePointToSelf(PointEndReason.PlayerTouchOpponent, $"Giving point to {lastHitByTeam} because {lastHitByTeam} hit {OtherTeam(lastHitByTeam)}");
                    return;
                }
            }
            else if (tag == "Net")
            {
                if (timesBouncedOnFloor == 0)
                {
                    EpisodeNetHits += 1;

                    if (environmentController != null && environmentController.LogEvents && TrainingRunLogger.IsInitialized)
                    {
                        Vector3 p = ballRb != null ? ballRb.transform.localPosition : Vector3.zero;
                        Vector3 v = ballRb != null ? ballRb.velocity : Vector3.zero;
                        TrainingRunLogger.LogEvent(string.Join(",",
                            TrainingRunLogger.CsvEscape(TrainingRunLogger.RunId),
                            TrainingRunLogger.CsvEscape(DateTime.UtcNow.ToString("o")),
                            TrainingRunLogger.I(environmentController.environmentId),
                            TrainingRunLogger.I(environmentController.GetCurrentEpisodeIndex()),
                            TrainingRunLogger.CsvEscape("net"),
                            TrainingRunLogger.CsvEscape(lastHitByTeam.ToString()),
                            TrainingRunLogger.CsvEscape(""),
                            TrainingRunLogger.CsvEscape("direct"),
                            TrainingRunLogger.F(p.x),
                            TrainingRunLogger.F(p.y),
                            TrainingRunLogger.F(p.z),
                            TrainingRunLogger.F(v.x),
                            TrainingRunLogger.F(v.y),
                            TrainingRunLogger.F(v.z)
                        ));
                    }

                    GivePointToOpponent(PointEndReason.NetDirect, $"Giving point to {OtherTeam(lastHitByTeam)} because {lastHitByTeam} has hit the net");
                    return;
                }
                else if (timesBouncedOnFloor >= 1)
                {
                    EpisodeNetHits += 1;

                    if (environmentController != null && environmentController.LogEvents && TrainingRunLogger.IsInitialized)
                    {
                        Vector3 p = ballRb != null ? ballRb.transform.localPosition : Vector3.zero;
                        Vector3 v = ballRb != null ? ballRb.velocity : Vector3.zero;
                        TrainingRunLogger.LogEvent(string.Join(",",
                            TrainingRunLogger.CsvEscape(TrainingRunLogger.RunId),
                            TrainingRunLogger.CsvEscape(DateTime.UtcNow.ToString("o")),
                            TrainingRunLogger.I(environmentController.environmentId),
                            TrainingRunLogger.I(environmentController.GetCurrentEpisodeIndex()),
                            TrainingRunLogger.CsvEscape("net"),
                            TrainingRunLogger.CsvEscape(lastHitByTeam.ToString()),
                            TrainingRunLogger.CsvEscape(""),
                            TrainingRunLogger.CsvEscape("after_bounce"),
                            TrainingRunLogger.F(p.x),
                            TrainingRunLogger.F(p.y),
                            TrainingRunLogger.F(p.z),
                            TrainingRunLogger.F(v.x),
                            TrainingRunLogger.F(v.y),
                            TrainingRunLogger.F(v.z)
                        ));
                    }

                    GivePointToSelf(PointEndReason.NetAfterBounce, $"Giving point to {lastHitByTeam} because ball bounced once and hit the net");
                    return;
                }
            }
            else if (tag == "Floor")
            {
                checkLocked = true;

                if (hasToBounceOnService)
                {
                    hasToBounceOnService = false;
                }
                else
                {
                    bouncedFloor = true;
                    bouncingPosition = transform.localPosition;
                }

                Vector3 reflectedVelocity = Vector3.Reflect(velocityNow, collisionNormal);

                switch (efecto)
                {
                    case Efecto.Plano:
                        Vector3 velocity = CoefficientRestitution_Floor * reflectedVelocity;
                        velocity.y = Mathf.Abs(velocity.y);
                        AddForce(velocity);
                        break;
                    case Efecto.Slice:
                        Vector3 velocity_slice = CoefficientRestitution_Slice * reflectedVelocity;
                        velocity_slice.y = Mathf.Abs(velocity_slice.y);
                        efecto = Efecto.Plano;
                        AddForce(velocity_slice);
                        break;
                    case Efecto.Topspin:
                        Vector3 velocity_topspin = CoefficientRestitution_Topspin * reflectedVelocity;
                        velocity_topspin.y = Mathf.Abs(velocity_topspin.y);
                        efecto = Efecto.Plano;
                        AddForce(velocity_topspin);
                        break;
                }
            }
            else if (tag == "Wall")
            {
                checkLocked = true;
                bouncedWall = true;
                bouncingPosition = transform.localPosition;

                Vector3 reflectedVelocity = Vector3.Reflect(velocityNow, collisionNormal);
                Vector3 velocity = CoefficientRestitution_Wall * reflectedVelocity;
                velocity.y = Mathf.Abs(velocity.y);
                AddForce(velocity);
            }
        }
    }

    // OBTENER EQUIPO CONTRARIO
    
    private Team OtherTeam(Team team)
    {
        if (lastHitByTeam == Team.T1) return Team.T2;
        else return Team.T1;
    }

    
    // GESTIÓN DE PUNTOS (CON DELAY)
    
    Team pendingRewardTeam = 0;
    PointEndReason pendingReason = PointEndReason.Unknown;
    string pendingDebugMessage = "";

    private void GivePointToOpponent(PointEndReason reason, string debugMessage)
    {
        if (!pointJustGiven)
        {
            environmentController.StopPlayersMovement();
            ResetBall();
            pendingRewardTeam = OtherTeam(lastHitByTeam);
            pendingReason = reason;
            pendingDebugMessage = debugMessage;

            if (environmentController != null && environmentController.LogEvents && TrainingRunLogger.IsInitialized)
            {
                Vector3 p = ballRb != null ? ballRb.transform.localPosition : Vector3.zero;
                Vector3 v = ballRb != null ? ballRb.velocity : Vector3.zero;
                TrainingRunLogger.LogEvent(string.Join(",",
                    TrainingRunLogger.CsvEscape(TrainingRunLogger.RunId),
                    TrainingRunLogger.CsvEscape(DateTime.UtcNow.ToString("o")),
                    TrainingRunLogger.I(environmentController.environmentId),
                    TrainingRunLogger.I(environmentController.GetCurrentEpisodeIndex()),
                    TrainingRunLogger.CsvEscape("point"),
                    TrainingRunLogger.CsvEscape(pendingRewardTeam.ToString()),
                    TrainingRunLogger.CsvEscape(""),
                    TrainingRunLogger.CsvEscape(reason.ToString()),
                    TrainingRunLogger.F(p.x),
                    TrainingRunLogger.F(p.y),
                    TrainingRunLogger.F(p.z),
                    TrainingRunLogger.F(v.x),
                    TrainingRunLogger.F(v.y),
                    TrainingRunLogger.F(v.z)
                ));
            }

            pointJustGiven = true;
        }
    }

    private void GivePointToSelf(PointEndReason reason, string debugMessage)
    {
        if (!pointJustGiven)
        {
            environmentController.StopPlayersMovement();
            ResetBall();
            pendingRewardTeam = lastHitByTeam;
            pendingReason = reason;
            pendingDebugMessage = debugMessage;

            if (environmentController != null && environmentController.LogEvents && TrainingRunLogger.IsInitialized)
            {
                Vector3 p = ballRb != null ? ballRb.transform.localPosition : Vector3.zero;
                Vector3 v = ballRb != null ? ballRb.velocity : Vector3.zero;
                TrainingRunLogger.LogEvent(string.Join(",",
                    TrainingRunLogger.CsvEscape(TrainingRunLogger.RunId),
                    TrainingRunLogger.CsvEscape(DateTime.UtcNow.ToString("o")),
                    TrainingRunLogger.I(environmentController.environmentId),
                    TrainingRunLogger.I(environmentController.GetCurrentEpisodeIndex()),
                    TrainingRunLogger.CsvEscape("point"),
                    TrainingRunLogger.CsvEscape(pendingRewardTeam.ToString()),
                    TrainingRunLogger.CsvEscape(""),
                    TrainingRunLogger.CsvEscape(reason.ToString()),
                    TrainingRunLogger.F(p.x),
                    TrainingRunLogger.F(p.y),
                    TrainingRunLogger.F(p.z),
                    TrainingRunLogger.F(v.x),
                    TrainingRunLogger.F(v.y),
                    TrainingRunLogger.F(v.z)
                ));
            }

            pointJustGiven = true;
        }
    }

     
    // MÉTODOS PÚBLICOS DE ESTADO PARA EL ENTORNO / SERVICIO
    public void BounceOnService()
    {
        hasToBounceOnService = true;
        Gravity = true;
        trajectCalc = true;
        velocityTraject = new Vector3(0, -10, 0);
    }

    public bool BallCanBeServed()
    {
        return hasToBounceOnService == false && ballRb.transform.localPosition.y >= 1;
    }

    public bool PointJustGiven()
    {
        return pointJustGiven;
    }

    public bool BallIsLocked()
    {
        return ballIsLocked;
    }

    
    // APLICAR FUERZA Y ACTUALIZAR TRAJECTORIA
    
    public void AddForce(Vector3 force)
    {
        Gravity = true;
        trajectCalc = true;
        velocityTraject = force;
        recive_force_Position = ballRb.transform.localPosition;
        tiempoAcumulado = 0;
    }

    public void ServeBall(Team team, Side side, Vector3 force, PlayerId serverPlayer)
    {
        ballIsLocked = true;

        environmentController.UpdatePlayersRoles(team);
        environmentController.ClearTrajectory();
        environmentController.ClearKeyPositions();
        environmentController.AllowPlayersMovement();

        ChangeTrailRendererColor(team);

        lastHitByTeam = team;
        lastHitByPlayerId = serverPlayer;
        serverPlayerId = serverPlayer;

        if (team == Team.T1)
        {
            EpisodeHitsT1 += 1;
            if (serverPlayer == PlayerId.T1_1) EpisodeHitsT1_1 += 1;
            else if (serverPlayer == PlayerId.T1_2) EpisodeHitsT1_2 += 1;
        }
        else if (team == Team.T2)
        {
            EpisodeHitsT2 += 1;
            if (serverPlayer == PlayerId.T2_1) EpisodeHitsT2_1 += 1;
            else if (serverPlayer == PlayerId.T2_2) EpisodeHitsT2_2 += 1;
        }
        
        
        // NUEVO v3: Registrar el saque como golpe con tipo 1 (plano)
        
        if (environmentController != null && TrainingRunLogger.IsInitialized)
        {
            TrainingRunLogger.RecordHit(environmentController.environmentId, serverPlayer, 1);
        }

        if (environmentController != null && environmentController.LogEvents && TrainingRunLogger.IsInitialized)
        {
            Vector3 p = ballRb != null ? ballRb.transform.localPosition : Vector3.zero;
            Vector3 v = ballRb != null ? ballRb.velocity : Vector3.zero;
            TrainingRunLogger.LogEvent(string.Join(",",
                TrainingRunLogger.CsvEscape(TrainingRunLogger.RunId),
                TrainingRunLogger.CsvEscape(DateTime.UtcNow.ToString("o")),
                TrainingRunLogger.I(environmentController.environmentId),
                TrainingRunLogger.I(environmentController.GetCurrentEpisodeIndex()),
                TrainingRunLogger.CsvEscape("serve"),
                TrainingRunLogger.CsvEscape(team.ToString()),
                TrainingRunLogger.CsvEscape(serverPlayer.ToString()),
                TrainingRunLogger.CsvEscape("serve"),
                TrainingRunLogger.F(p.x),
                TrainingRunLogger.F(p.y),
                TrainingRunLogger.F(p.z),
                TrainingRunLogger.F(v.x),
                TrainingRunLogger.F(v.y),
                TrainingRunLogger.F(v.z)
            ));
        }

        ballRb.velocity = Vector3.zero;
        timesBallHit += 1;

        environmentController.SimulateTrajectory(ballRb.transform.localPosition, force, team, Efecto.Plano);

        isServeBall = true;
        serverSide = side;
        timesBouncedOnFloor = 0;
        trailRenderer.emitting = true;

        AddForce(force);
        if (eventManager != null)
        {
            var eventData = new GameEventData(GameEventType.ServeExecuted)
            {
                TeamInvolved = team,
                PlayerInvolved = serverPlayer,
                Position = ballRb.transform.localPosition
            };
            eventManager.TriggerEvent(eventData);
        }
    }

    public void ServeBall(Team team, Side side, Vector3 force)
    {
        ServeBall(team, side, force, PlayerId.T1_1);
    }

    public void HitBall(Team team, Vector3 force, int hitType, PlayerId hitterId)
    {
        switch (hitType)
        {
            case 1: efecto = Efecto.Plano; break;
            case 2: efecto = Efecto.Slice; break;
            case 3: efecto = Efecto.Topspin; break;
        }

        ballIsLocked = true;

        environmentController.UpdatePlayersRoles(team);
        environmentController.ClearTrajectory();
        environmentController.ClearKeyPositions();

        ChangeTrailRendererColor(team);

        lastHitByTeam = team;
        lastHitByPlayerId = hitterId;

        // Counters
        if (team == Team.T1)
        {
            EpisodeHitsT1 += 1;
            if (hitterId == PlayerId.T1_1) EpisodeHitsT1_1 += 1;
            else if (hitterId == PlayerId.T1_2) EpisodeHitsT1_2 += 1;
        }
        else if (team == Team.T2)
        {
            EpisodeHitsT2 += 1;
            if (hitterId == PlayerId.T2_1) EpisodeHitsT2_1 += 1;
            else if (hitterId == PlayerId.T2_2) EpisodeHitsT2_2 += 1;
        }
        
        // 
        // NUEVO: Registrar el golpe con tipo para estadísticas
        if (environmentController != null && TrainingRunLogger.IsInitialized)
        {
            TrainingRunLogger.RecordHit(environmentController.environmentId, hitterId, hitType);
        }

        if (environmentController != null && environmentController.LogEvents && TrainingRunLogger.IsInitialized)
        {
            Vector3 p = ballRb != null ? ballRb.transform.localPosition : transform.localPosition;
            Vector3 v = force;
            TrainingRunLogger.LogEvent(string.Join(",",
                TrainingRunLogger.CsvEscape(TrainingRunLogger.RunId),
                TrainingRunLogger.CsvEscape(DateTime.UtcNow.ToString("o")),
                TrainingRunLogger.I(environmentController.environmentId),
                TrainingRunLogger.I(environmentController.GetCurrentEpisodeIndex()),
                TrainingRunLogger.CsvEscape("hit"),
                TrainingRunLogger.CsvEscape(team.ToString()),
                TrainingRunLogger.CsvEscape(hitterId.ToString()),
                TrainingRunLogger.CsvEscape(hitType.ToString()),
                TrainingRunLogger.F(p.x),
                TrainingRunLogger.F(p.y),
                TrainingRunLogger.F(p.z),
                TrainingRunLogger.F(v.x),
                TrainingRunLogger.F(v.y),
                TrainingRunLogger.F(v.z)
            ));
        }

        ballRb.velocity = Vector3.zero;
        timesBallHit += 1;

        environmentController.SimulateTrajectory(ballRb.transform.localPosition, force, team, efecto);

        isServeBall = false;
        timesBouncedOnFloor = 0;

        AddForce(force);

        // NUEVO: Emitir evento de golpe DESPUÉS de toda la lógica original
        
        if (eventManager != null)
        {
            var eventData = new GameEventData(GameEventType.BallHitByTeam)
            {
                TeamInvolved = team,
                PlayerInvolved = hitterId,
                Position = ballRb.transform.localPosition
            };
            eventManager.TriggerEvent(eventData);
        }
    }

    public void HitBall(Team team, Vector3 force, int hitType)
    {
        HitBall(team, force, hitType, PlayerId.T1_1);
    }
    private void ChangeTrailRendererColor(Team team)
    {
        if (team == Team.T1)
        {
            trailRenderer.startColor = _orange;
            trailRenderer.endColor = _orange;
        }
        else
        {
            trailRenderer.startColor = _purple;
            trailRenderer.endColor = _purple;
        }
    }

    
    // RESET COMPLETO DE LA BOLA
    
    public void ResetBall()
    {
        tiempoAcumulado = 0;
        trailRenderer.emitting = false;

        ballRb.transform.localPosition = new Vector3(0, 20, 0);

        velocityTraject = Vector3.zero;
        velocityNow = Vector3.zero;

        this.transform.rotation = Quaternion.identity;

        timesBouncedOnFloor = 0;
        bouncedFloor = false;
        bouncedWall = false;
        timesBallHit = 0;

        Gravity = false;
        trajectCalc = false;

        
        // NUEVO: Resetear tracking de cruce de red en el EventManager
        if (eventManager != null)
        {
            eventManager.ResetNetCrossing();
        }
    }

    
    // COLOCAR LA BOLA SEGÚN QUIÉN SACA Y DESDE QUÉ LADO
    public void UpdateBallPosition(Team team, Side side)
    {
        switch (team)
        {
            case Team.T1:
                switch (side)
                {
                    case Side.Left:
                        ballRb.transform.localPosition = new Vector3(-initialPosition.x, initialPosition.y, initialPosition.z);
                        break;
                    case Side.Right:
                        ballRb.transform.localPosition = initialPosition;
                        break;
                }
                break;
            case Team.T2:
                switch (side)
                {
                    case Side.Left:
                        ballRb.transform.localPosition = new Vector3(initialPosition.x, initialPosition.y, -initialPosition.z);
                        break;
                    case Side.Right:
                        ballRb.transform.localPosition = new Vector3(-initialPosition.x, initialPosition.y, -initialPosition.z);
                        break;
                }
                break;
        }

        recive_force_Position = ballRb.transform.localPosition;
    }

    
    // CÁLCULO DE LA FUERZA (VECTOR DE VELOCIDAD)
    public Vector3 CalculateForce(Team team, float yMax, float xGrid, float zGrid, int hitType)
    {
        float gravity = Physics.gravity.y;

        switch (hitType)
        {
            case 1: break;
            case 2: gravity = gravity_slice; break;
            case 3: break;
        }

        xTarget = -2 * (10f / 6) + (10f / 6) * xGrid;
        zTarget = (10f / 6 * 5) - (10f / 6) * zGrid;

        if (team == Team.T2)
        {
            zTarget *= -1;
            xTarget *= -1;
        }

        float speed = ballRb.velocity.magnitude;
        float noise = speed / 10.0f;

        zTarget += UnityEngine.Random.Range(-noise, noise);
        xTarget += UnityEngine.Random.Range(-noise, noise);

        float zStart = ballRb.transform.localPosition.z;
        float xStart = ballRb.transform.localPosition.x;
        float yStart = ballRb.transform.localPosition.y;

        if (yMax < yStart) yMax = yStart;

        float yVelocity = Mathf.Sqrt((yStart - yMax) * 2 * (gravity));

        float t = (-yVelocity - Mathf.Sqrt(yVelocity * yVelocity - 2 * gravity * yStart)) / gravity;
        if (t < 0)
            t = (-yVelocity + Mathf.Sqrt(yVelocity * yVelocity - 2 * gravity * yStart)) / gravity;

        float zVelocity = (zTarget - zStart) / t;
        float xVelocity = (xTarget - xStart) / t;

        return new Vector3(xVelocity, yVelocity, zVelocity);
    }
    
    public Team GetLastHitByTeam()
    {
        return lastHitByTeam;
    }

    public Vector3 GetBallLocalPosition()
    {
        return ballRb.transform.localPosition;
    }
}