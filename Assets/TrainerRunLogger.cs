using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Unity.MLAgents;
using UnityEngine;

/// <summary>
/// TrainerRunLogger v3 - VERSIÓN MEJORADA
/// 
/// Mejoras respecto a v1/v2:
/// - episodes.csv: Añade posiciones finales de jugadores, velocidad media, último golpeador, tiempo simulación
/// - actions.csv: NUEVO - Registro de cada acción/golpe con detalles
/// - decisions.csv: NUEVO - Contador de decisiones por agente (crítico para comparar v1 vs v2)
/// - event_stats.csv: NUEVO (solo v2) - Estadísticas del GameEventManager
/// - hit_types.csv: NUEVO - Distribución de tipos de golpe por episodio
/// 
/// Diseñado para capturar toda la información necesaria para documentar
/// la evolución del entrenamiento y comparar versiones.
/// </summary>
public static class TrainingRunLogger
{
    #region Data Classes
    
    [Serializable]
    public class NamedValue
    {
        public string name;
        public string value;

        public NamedValue(string name, string value)
        {
            this.name = name;
            this.value = value;
        }
    }

    [Serializable]
    public class RunManifest
    {
        public string run_id;
        public string run_tag;
        public string start_time_utc;
        public string unity_version;
        public string product_name;
        public string platform;
        public float fixed_delta_time;
        public float time_scale;
        public string logger_version = "v3";

        public bool mlagents_communicator_on;
        public int mlagents_trainer_port;

        public string trainer_yaml_source_path;
        public string trainer_yaml_copied_as;

        public List<NamedValue> environment_controller = new List<NamedValue>();
        public List<NamedValue> ball_controller = new List<NamedValue>();
        public List<NamedValue> serve_controller = new List<NamedValue>();
        public List<NamedValue> score_controller = new List<NamedValue>();
        public List<NamedValue> agents_controller = new List<NamedValue>();
        public List<NamedValue> key_positions_controller = new List<NamedValue>();
        public List<NamedValue> trajectory_controller = new List<NamedValue>();
        public List<NamedValue> game_event_manager = new List<NamedValue>();
        public List<NamedValue> agents_behavior = new List<NamedValue>();
    }
    
    /// <summary>
    /// Estructura para acumular estadísticas de tipos de golpe por episodio
    /// </summary>
    public class HitTypeStats
    {
        public int Flat = 0;      // hitType 1
        public int Slice = 0;     // hitType 2
        public int Topspin = 0;   // hitType 3
        public int Lob = 0;       // hitType 4
        public int Smash = 0;     // hitType 5
        
        public void Reset()
        {
            Flat = Slice = Topspin = Lob = Smash = 0;
        }
        
        public void RecordHit(int hitType)
        {
            switch (hitType)
            {
                case 1: Flat++; break;
                case 2: Slice++; break;
                case 3: Topspin++; break;
                case 4: Lob++; break;
                case 5: Smash++; break;
            }
        }
        
        public int Total => Flat + Slice + Topspin + Lob + Smash;
    }
    
    /// <summary>
    /// Estadísticas por jugador para el episodio actual
    /// </summary>
    public class PlayerEpisodeStats
    {
        public PlayerId PlayerId;
        public int Decisions = 0;
        public int Hits = 0;
        public float DistanceTraveled = 0f;
        public Vector3 LastPosition;
        public Vector3 FinalPosition;
        public int RoleChanges = 0;
        public Role LastRole;
        
        public HitTypeStats HitTypes = new HitTypeStats();
        
        public void Reset(Vector3 startPosition, Role startRole)
        {
            Decisions = 0;
            Hits = 0;
            DistanceTraveled = 0f;
            LastPosition = startPosition;
            FinalPosition = startPosition;
            RoleChanges = 0;
            LastRole = startRole;
            HitTypes.Reset();
        }
        
        public void UpdatePosition(Vector3 newPosition)
        {
            DistanceTraveled += Vector3.Distance(LastPosition, newPosition);
            LastPosition = newPosition;
            FinalPosition = newPosition;
        }
        
        public void UpdateRole(Role newRole)
        {
            if (newRole != LastRole)
            {
                RoleChanges++;
                LastRole = newRole;
            }
        }
    }
    
    /// <summary>
    /// Estadísticas del GameEventManager (solo v2)
    /// </summary>
    public class EventManagerStats
    {
        public int TotalEvents = 0;
        public int TotalDecisions = 0;
        
        // Por tipo de evento
        public int BallHitEvents = 0;
        public int BallBounceFloorEvents = 0;
        public int BallBounceWallEvents = 0;
        public int BallCrossedNetEvents = 0;
        public int BallEnteredRangeEvents = 0;
        public int BallExitedRangeEvents = 0;
        public int RoleChangedEvents = 0;
        public int PointStartedEvents = 0;
        public int ServeExecutedEvents = 0;
        public int TimeoutFallbackEvents = 0;
        
        public void Reset()
        {
            TotalEvents = TotalDecisions = 0;
            BallHitEvents = BallBounceFloorEvents = BallBounceWallEvents = 0;
            BallCrossedNetEvents = BallEnteredRangeEvents = BallExitedRangeEvents = 0;
            RoleChangedEvents = PointStartedEvents = ServeExecutedEvents = TimeoutFallbackEvents = 0;
        }
        
        public void RecordEvent(int eventType)
        {
            TotalEvents++;
            switch (eventType)
            {
                case 0: BallHitEvents++; break;
                case 1: BallBounceFloorEvents++; break;
                case 2: BallBounceWallEvents++; break;
                case 3: BallCrossedNetEvents++; break;
                case 4: BallEnteredRangeEvents++; break;
                case 5: BallExitedRangeEvents++; break;
                case 6: RoleChangedEvents++; break;
                case 7: PointStartedEvents++; break;
                case 8: ServeExecutedEvents++; break;
                case 9: TimeoutFallbackEvents++; break;
            }
        }
    }
    
    #endregion

    #region State
    
    private static readonly object _lock = new object();
    private static bool _initialized = false;

    private static string _runFolder = "";
    private static string _runId = "";
    private static string _runTag = "";

    private static StreamWriter _episodesWriter;
    private static StreamWriter _eventsWriter;
    private static StreamWriter _actionsWriter;      // NUEVO
    private static StreamWriter _decisionsWriter;    // NUEVO
    private static StreamWriter _hitTypesWriter;     // NUEVO
    
    // Estadísticas acumuladas por episodio (por environment)
    private static Dictionary<int, Dictionary<PlayerId, PlayerEpisodeStats>> _playerStats = 
        new Dictionary<int, Dictionary<PlayerId, PlayerEpisodeStats>>();
    private static Dictionary<int, HitTypeStats> _episodeHitTypes = new Dictionary<int, HitTypeStats>();
    private static Dictionary<int, EventManagerStats> _eventStats = new Dictionary<int, EventManagerStats>();
    private static Dictionary<int, float> _episodeBallSpeedSum = new Dictionary<int, float>();
    private static Dictionary<int, int> _episodeBallSpeedCount = new Dictionary<int, int>();
    private static Dictionary<int, PlayerId> _lastHitterByEnv = new Dictionary<int, PlayerId>();
    private static Dictionary<int, int> _simulationStepsCount = new Dictionary<int, int>();

    public static bool IsInitialized => _initialized;
    public static string RunFolder => _runFolder;
    public static string RunId => _runId;
    
    #endregion

    #region Initialization
    
    public static void Initialize(EnvironmentControllerX env)
    {
        if (env == null) return;

        lock (_lock)
        {
            if (_initialized) return;

            _runTag = SanitizeTag(env.RunTag);
            _runId = $"{DateTime.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N").Substring(0, 8)}";
            string baseFolder = GetBaseFolder();
            _runFolder = Path.Combine(baseFolder, $"run_{DateTime.UtcNow:yyyy-MM-dd_HH-mm-ss}_{_runTag}_{_runId}");

            Directory.CreateDirectory(_runFolder);

            // ========== EPISODES.CSV (MEJORADO) ==========
            _episodesWriter = new StreamWriter(Path.Combine(_runFolder, "episodes.csv"), append: false, Encoding.UTF8);
            _episodesWriter.WriteLine(string.Join(",",
                // Identificación
                "run_id", "timestamp_utc", "env_id", "episode_idx",
                // Resultado
                "winner_team", "server_team", "server_player", "reason_code",
                // Duración
                "rally_steps", "rally_seconds", "simulation_steps",
                // Contadores de golpes
                "hits_t1", "hits_t2", "hits_t1_1", "hits_t1_2", "hits_t2_1", "hits_t2_2",
                // Contadores de eventos
                "bounces", "net_hits", "wall_hits", "outs",
                // Tipos de golpe (NUEVO)
                "flat_hits", "slice_hits", "topspin_hits", "lob_hits", "smash_hits",
                // Información adicional (NUEVO)
                "last_hitter", "avg_ball_speed",
                // Posiciones finales de jugadores (NUEVO)
                "t1_1_final_x", "t1_1_final_z", "t1_2_final_x", "t1_2_final_z",
                "t2_1_final_x", "t2_1_final_z", "t2_2_final_x", "t2_2_final_z",
                // Distancias recorridas (NUEVO)
                "t1_1_distance", "t1_2_distance", "t2_1_distance", "t2_2_distance",
                // Decisiones por jugador (NUEVO - crítico para v2)
                "t1_1_decisions", "t1_2_decisions", "t2_1_decisions", "t2_2_decisions",
                // Decay y recompensas
                "shaping_multiplier",
                "reward_terminal_t1", "reward_terminal_t2",
                "reward_hitting_t1", "reward_hitting_t2",
                "reward_receiver_proximity_t1", "reward_receiver_proximity_t2",
                "reward_keypos_approach_t1", "reward_keypos_approach_t2",
                "reward_keypos_stay_t1", "reward_keypos_stay_t2",
                "reward_keypos_penalty_t1", "reward_keypos_penalty_t2",
                "reward_other_t1", "reward_other_t2",
                "reward_total_t1", "reward_total_t2",
                // Métricas de coordinación
                "avg_receiver_dist_to_ball", "receiver_switches",
                // Posición final de la bola
                "ball_final_x", "ball_final_y", "ball_final_z"
            ));
            _episodesWriter.Flush();

            // ========== EVENTS.CSV (igual que antes) ==========
            _eventsWriter = new StreamWriter(Path.Combine(_runFolder, "events.csv"), append: false, Encoding.UTF8);
            _eventsWriter.WriteLine(string.Join(",",
                "run_id", "timestamp_utc", "env_id", "episode_idx",
                "event_type", "team", "player", "info",
                "ball_x", "ball_y", "ball_z", "ball_vx", "ball_vy", "ball_vz"
            ));
            _eventsWriter.Flush();

            // ========== ACTIONS.CSV (NUEVO) ==========
            _actionsWriter = new StreamWriter(Path.Combine(_runFolder, "actions.csv"), append: false, Encoding.UTF8);
            _actionsWriter.WriteLine(string.Join(",",
                "run_id", "timestamp_utc", "env_id", "episode_idx",
                "player_id", "action_type", "hit_type",
                "target_x", "target_z", "ball_target_x", "ball_target_z",
                "player_x", "player_z", "ball_x", "ball_y", "ball_z",
                "role", "ball_on_range"
            ));
            _actionsWriter.Flush();

            // ========== DECISIONS.CSV (NUEVO - para v2) ==========
            _decisionsWriter = new StreamWriter(Path.Combine(_runFolder, "decisions.csv"), append: false, Encoding.UTF8);
            _decisionsWriter.WriteLine(string.Join(",",
                "run_id", "timestamp_utc", "env_id", "episode_idx",
                "player_id", "event_type", "time_since_last_decision",
                "player_x", "player_z", "ball_x", "ball_y", "ball_z"
            ));
            _decisionsWriter.Flush();

            // ========== HIT_TYPES.CSV (NUEVO) ==========
            _hitTypesWriter = new StreamWriter(Path.Combine(_runFolder, "hit_types.csv"), append: false, Encoding.UTF8);
            _hitTypesWriter.WriteLine(string.Join(",",
                "run_id", "timestamp_utc", "env_id", "episode_idx",
                "team", "player", "hit_type", "hit_type_name",
                "ball_x", "ball_y", "ball_z",
                "target_x", "target_z"
            ));
            _hitTypesWriter.Flush();

            // Manifest
            var manifest = BuildManifest(env);
            string manifestPath = Path.Combine(_runFolder, "run_manifest.json");
            File.WriteAllText(manifestPath, JsonUtility.ToJson(manifest, prettyPrint: true));

            // Optional: copy trainer yaml
            TryCopyTrainerYaml(env, manifest);

            // Rewrite manifest if YAML copy updated it
            File.WriteAllText(manifestPath, JsonUtility.ToJson(manifest, prettyPrint: true));

            Debug.Log($"[TrainingRunLogger v3] Initialized run folder: {_runFolder}");
            _initialized = true;
        }
    }
    
    #endregion

    #region Public Logging Methods
    
    public static void LogEpisode(string csvLine)
    {
        if (string.IsNullOrEmpty(csvLine)) return;
        lock (_lock)
        {
            if (!_initialized || _episodesWriter == null) return;
            _episodesWriter.WriteLine(csvLine);
            _episodesWriter.Flush();
        }
    }

    public static void LogEvent(string csvLine)
    {
        if (string.IsNullOrEmpty(csvLine)) return;
        lock (_lock)
        {
            if (!_initialized || _eventsWriter == null) return;
            _eventsWriter.WriteLine(csvLine);
            _eventsWriter.Flush();
        }
    }
    
    /// <summary>
    /// NUEVO: Log de acciones detalladas
    /// </summary>
    public static void LogAction(string csvLine)
    {
        if (string.IsNullOrEmpty(csvLine)) return;
        lock (_lock)
        {
            if (!_initialized || _actionsWriter == null) return;
            _actionsWriter.WriteLine(csvLine);
            _actionsWriter.Flush();
        }
    }
    
    /// <summary>
    /// NUEVO: Log de decisiones (para v2 event-based)
    /// </summary>
    public static void LogDecision(string csvLine)
    {
        if (string.IsNullOrEmpty(csvLine)) return;
        lock (_lock)
        {
            if (!_initialized || _decisionsWriter == null) return;
            _decisionsWriter.WriteLine(csvLine);
            _decisionsWriter.Flush();
        }
    }
    
    /// <summary>
    /// NUEVO: Log de tipos de golpe
    /// </summary>
    public static void LogHitType(string csvLine)
    {
        if (string.IsNullOrEmpty(csvLine)) return;
        lock (_lock)
        {
            if (!_initialized || _hitTypesWriter == null) return;
            _hitTypesWriter.WriteLine(csvLine);
            _hitTypesWriter.Flush();
        }
    }
    
    #endregion

    #region Statistics Tracking (NUEVO)
    
    /// <summary>
    /// Inicializa las estadísticas para un nuevo episodio
    /// </summary>
    public static void InitEpisodeStats(int envId, IEnumerable<PadelAgentX> agents)
    {
        lock (_lock)
        {
            if (!_playerStats.ContainsKey(envId))
            {
                _playerStats[envId] = new Dictionary<PlayerId, PlayerEpisodeStats>();
            }
            
            foreach (var agent in agents)
            {
                if (agent == null) continue;
                if (!_playerStats[envId].ContainsKey(agent.playerId))
                {
                    _playerStats[envId][agent.playerId] = new PlayerEpisodeStats { PlayerId = agent.playerId };
                }
                _playerStats[envId][agent.playerId].Reset(agent.transform.localPosition, agent.GetRole());
            }
            
            if (!_episodeHitTypes.ContainsKey(envId))
                _episodeHitTypes[envId] = new HitTypeStats();
            _episodeHitTypes[envId].Reset();
            
            if (!_eventStats.ContainsKey(envId))
                _eventStats[envId] = new EventManagerStats();
            _eventStats[envId].Reset();
            
            _episodeBallSpeedSum[envId] = 0f;
            _episodeBallSpeedCount[envId] = 0;
            _simulationStepsCount[envId] = 0;
        }
    }
    
    /// <summary>
    /// Registra una decisión de un agente
    /// </summary>
    public static void RecordDecision(int envId, PlayerId playerId)
    {
        lock (_lock)
        {
            // Auto-inicializar si no existe
            if (!_playerStats.ContainsKey(envId))
            {
                _playerStats[envId] = new Dictionary<PlayerId, PlayerEpisodeStats>();
            }
            if (!_playerStats[envId].ContainsKey(playerId))
            {
                _playerStats[envId][playerId] = new PlayerEpisodeStats { PlayerId = playerId };
            }
            _playerStats[envId][playerId].Decisions++;
        }
    }
    
    /// <summary>
    /// Registra un golpe
    /// </summary>
    public static void RecordHit(int envId, PlayerId playerId, int hitType)
    {
        lock (_lock)
        {
            // Auto-inicializar playerStats si no existe
            if (!_playerStats.ContainsKey(envId))
            {
                _playerStats[envId] = new Dictionary<PlayerId, PlayerEpisodeStats>();
            }
            if (!_playerStats[envId].ContainsKey(playerId))
            {
                _playerStats[envId][playerId] = new PlayerEpisodeStats { PlayerId = playerId };
            }
            _playerStats[envId][playerId].Hits++;
            _playerStats[envId][playerId].HitTypes.RecordHit(hitType);
            
            // Auto-inicializar hitTypes si no existe
            if (!_episodeHitTypes.ContainsKey(envId))
            {
                _episodeHitTypes[envId] = new HitTypeStats();
            }
            _episodeHitTypes[envId].RecordHit(hitType);
            
            _lastHitterByEnv[envId] = playerId;
        }
    }
    
    /// <summary>
    /// Actualiza la posición de un jugador (para calcular distancia recorrida)
    /// </summary>
    public static void UpdatePlayerPosition(int envId, PlayerId playerId, Vector3 position, Role role)
    {
        lock (_lock)
        {
            // Auto-inicializar si no existe
            if (!_playerStats.ContainsKey(envId))
            {
                _playerStats[envId] = new Dictionary<PlayerId, PlayerEpisodeStats>();
            }
            if (!_playerStats[envId].ContainsKey(playerId))
            {
                _playerStats[envId][playerId] = new PlayerEpisodeStats { PlayerId = playerId };
                _playerStats[envId][playerId].Reset(position, role);
            }
            _playerStats[envId][playerId].UpdatePosition(position);
            _playerStats[envId][playerId].UpdateRole(role);
        }
    }
    
    /// <summary>
    /// Registra la velocidad de la bola (para calcular promedio)
    /// </summary>
    public static void RecordBallSpeed(int envId, float speed)
    {
        lock (_lock)
        {
            if (!_episodeBallSpeedSum.ContainsKey(envId))
            {
                _episodeBallSpeedSum[envId] = 0f;
                _episodeBallSpeedCount[envId] = 0;
            }
            _episodeBallSpeedSum[envId] += speed;
            _episodeBallSpeedCount[envId]++;
        }
    }
    
    /// <summary>
    /// Registra un evento del GameEventManager (solo v2)
    /// </summary>
    public static void RecordGameEvent(int envId, int eventType)
    {
        lock (_lock)
        {
            if (!_eventStats.ContainsKey(envId))
                _eventStats[envId] = new EventManagerStats();
            _eventStats[envId].RecordEvent(eventType);
        }
    }
    
    /// <summary>
    /// Incrementa el contador de pasos de simulación
    /// </summary>
    public static void IncrementSimulationStep(int envId)
    {
        lock (_lock)
        {
            if (!_simulationStepsCount.ContainsKey(envId))
                _simulationStepsCount[envId] = 0;
            _simulationStepsCount[envId]++;
        }
    }
    
    /// <summary>
    /// Obtiene las estadísticas del episodio actual para logging
    /// </summary>
    public static (Dictionary<PlayerId, PlayerEpisodeStats> playerStats, 
                   HitTypeStats hitTypes, 
                   EventManagerStats eventStats,
                   float avgBallSpeed,
                   PlayerId lastHitter,
                   int simulationSteps) GetEpisodeStats(int envId)
    {
        lock (_lock)
        {
            var playerStats = _playerStats.ContainsKey(envId) ? _playerStats[envId] : null;
            var hitTypes = _episodeHitTypes.ContainsKey(envId) ? _episodeHitTypes[envId] : new HitTypeStats();
            var eventStats = _eventStats.ContainsKey(envId) ? _eventStats[envId] : new EventManagerStats();
            
            float avgSpeed = 0f;
            if (_episodeBallSpeedCount.ContainsKey(envId) && _episodeBallSpeedCount[envId] > 0)
            {
                avgSpeed = _episodeBallSpeedSum[envId] / _episodeBallSpeedCount[envId];
            }
            
            var lastHitter = _lastHitterByEnv.ContainsKey(envId) ? _lastHitterByEnv[envId] : PlayerId.T1_1;
            var simSteps = _simulationStepsCount.ContainsKey(envId) ? _simulationStepsCount[envId] : 0;
            
            return (playerStats, hitTypes, eventStats, avgSpeed, lastHitter, simSteps);
        }
    }
    
    #endregion

    #region Utility Methods
    
    public static void Shutdown()
    {
        lock (_lock)
        {
            if (!_initialized) return;

            try
            {
                _episodesWriter?.Flush();
                _episodesWriter?.Close();
                _eventsWriter?.Flush();
                _eventsWriter?.Close();
                _actionsWriter?.Flush();
                _actionsWriter?.Close();
                _decisionsWriter?.Flush();
                _decisionsWriter?.Close();
                _hitTypesWriter?.Flush();
                _hitTypesWriter?.Close();
            }
            catch { /* ignore */ }

            _episodesWriter = null;
            _eventsWriter = null;
            _actionsWriter = null;
            _decisionsWriter = null;
            _hitTypesWriter = null;
            _initialized = false;
        }
    }

    public static string CsvEscape(string s)
    {
        if (s == null) return "";
        bool mustQuote = s.Contains(",") || s.Contains("\"") || s.Contains("\n") || s.Contains("\r");
        if (!mustQuote) return s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    public static string F(float v) => v.ToString("0.######", CultureInfo.InvariantCulture);
    public static string I(int v) => v.ToString(CultureInfo.InvariantCulture);
    
    /// <summary>
    /// Obtiene el nombre del tipo de golpe
    /// </summary>
    public static string HitTypeName(int hitType)
    {
        switch (hitType)
        {
            case 0: return "none";
            case 1: return "flat";
            case 2: return "slice";
            case 3: return "topspin";
            case 4: return "lob";
            case 5: return "smash";
            default: return "unknown";
        }
    }

    private static string GetBaseFolder()
    {
        if (Application.isEditor)
        {
            return Path.Combine(Application.dataPath, "TrainingLogs");
        }
        return Path.Combine(Application.persistentDataPath, "TrainingLogs");
    }

    private static string SanitizeTag(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return "run";
        foreach (char c in Path.GetInvalidFileNameChars())
        {
            tag = tag.Replace(c.ToString(), "_");
        }
        tag = tag.Trim();
        if (tag.Length > 32) tag = tag.Substring(0, 32);
        return tag;
    }

    private static RunManifest BuildManifest(EnvironmentControllerX env)
    {
        var manifest = new RunManifest
        {
            run_id = _runId,
            run_tag = _runTag,
            start_time_utc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            unity_version = Application.unityVersion,
            product_name = Application.productName,
            platform = Application.platform.ToString(),
            fixed_delta_time = Time.fixedDeltaTime,
            time_scale = Time.timeScale,
            trainer_yaml_source_path = env.TrainerYamlPath ?? "",
            trainer_yaml_copied_as = ""
        };

        try
        {
            manifest.mlagents_communicator_on = Academy.Instance.IsCommunicatorOn;
            manifest.mlagents_trainer_port = GetTrainerPortSafe();
        }
        catch
        {
            manifest.mlagents_communicator_on = false;
            manifest.mlagents_trainer_port = -1;
        }

        // Snapshot simple public fields
        AppendSnapshot(manifest.environment_controller, env, "EnvironmentControllerX");
        if (env.ballController != null) AppendSnapshot(manifest.ball_controller, env.ballController, "BallControllerX");
        if (env.serveController != null) AppendSnapshot(manifest.serve_controller, env.serveController, "ServeControllerX");
        if (env.scoreController != null) AppendSnapshot(manifest.score_controller, env.scoreController, "ScoreControllerX");
        if (env.agentsController != null) AppendSnapshot(manifest.agents_controller, env.agentsController, "AgentsControllerX");
        if (env.keyPositionsController != null) AppendSnapshot(manifest.key_positions_controller, env.keyPositionsController, "KeyPositionsController");
        if (env.trajectoryController != null) AppendSnapshot(manifest.trajectory_controller, env.trajectoryController, "TrajectoryController");
        
        // NUEVO: Snapshot del GameEventManager si existe
        if (env.eventManager != null) AppendSnapshot(manifest.game_event_manager, env.eventManager, "GameEventManager");

        // Behavior snapshot (if agents exist)
        try
        {
            if (env.agentsController != null)
            {
                var agents = env.agentsController.GetAllAgents();
                foreach (var agent in agents)
                {
                    if (agent == null) continue;
                    var bp = agent.GetComponent<Unity.MLAgents.Policies.BehaviorParameters>();
                    if (bp == null) continue;

                    manifest.agents_behavior.Add(new NamedValue($"{agent.playerId}/behavior_name", bp.BehaviorName));
                    manifest.agents_behavior.Add(new NamedValue($"{agent.playerId}/team_id", bp.TeamId.ToString(CultureInfo.InvariantCulture)));
                    manifest.agents_behavior.Add(new NamedValue($"{agent.playerId}/inference_device", bp.InferenceDevice.ToString()));
                    
                    // NUEVO: Registrar si usa decisiones basadas en eventos
                    manifest.agents_behavior.Add(new NamedValue($"{agent.playerId}/use_event_based", agent.useEventBasedDecisions.ToString()));
                }
            }
        }
        catch { /* ignore */ }

        return manifest;
    }

    private static int GetTrainerPortSafe()
    {
        try
        {
            var acad = Academy.Instance;
            if (acad == null) return -1;

            var prop = typeof(Academy).GetProperty("TrainerPort", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (prop != null && prop.PropertyType == typeof(int))
            {
                return (int)prop.GetValue(acad);
            }

            var field = typeof(Academy).GetField("TrainerPort", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (field != null && field.FieldType == typeof(int))
            {
                return (int)field.GetValue(acad);
            }
        }
        catch { }

        return -1;
    }
    
    private static void TryCopyTrainerYaml(EnvironmentControllerX env, RunManifest manifest)
    {
        if (env == null) return;
        if (string.IsNullOrWhiteSpace(env.TrainerYamlPath)) return;

        try
        {
            string src = env.TrainerYamlPath;
            if (!File.Exists(src))
            {
                Debug.LogWarning($"[TrainingRunLogger] TrainerYamlPath does not exist: {src}");
                return;
            }

            string dst = Path.Combine(_runFolder, "trainer_config.yaml");
            File.Copy(src, dst, overwrite: true);
            manifest.trainer_yaml_copied_as = "trainer_config.yaml";
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[TrainingRunLogger] Could not copy trainer YAML: {e.Message}");
        }
    }

    private static void AppendSnapshot(List<NamedValue> dst, MonoBehaviour component, string prefix)
    {
        if (dst == null || component == null) return;

        try
        {
            Type t = component.GetType();
            var fields = t.GetFields(BindingFlags.Instance | BindingFlags.Public);
            foreach (var f in fields)
            {
                object val = f.GetValue(component);
                if (val == null) continue;

                Type ft = f.FieldType;

                if (ft.IsEnum || ft == typeof(string) || ft == typeof(int) || ft == typeof(float) || ft == typeof(bool) || ft == typeof(double))
                {
                    dst.Add(new NamedValue($"{prefix}.{f.Name}", val.ToString()));
                }
                else if (ft == typeof(Vector3))
                {
                    Vector3 v = (Vector3)val;
                    dst.Add(new NamedValue($"{prefix}.{f.Name}", $"{v.x:F4},{v.y:F4},{v.z:F4}"));
                }
                else if (ft == typeof(Vector2))
                {
                    Vector2 v = (Vector2)val;
                    dst.Add(new NamedValue($"{prefix}.{f.Name}", $"{v.x:F4},{v.y:F4}"));
                }
            }
        }
        catch { /* ignore */ }
    }
    
    #endregion
}