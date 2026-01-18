using System.Collections;
using System.Collections.Generic;
using UnityEngine;


public class AgentsControllerX : MonoBehaviour
{
    // Lista configurada desde el Inspector con los 4 agentes (T1_1, T1_2, T2_1, T2_2)
    public List<PadelAgentX> padelAgentsList;
    private Dictionary<PlayerId, PadelAgentX> padelAgents = new Dictionary<PlayerId, PadelAgentX>();

    // Posiciones iniciales (en coordenadas locales) de cada jugador en la pista
    private static Vector3 T1RightLocalPosition = new Vector3(2.5f, 0.875f, -8);
    private static Vector3 T1LeftLocalPosition  = new Vector3(-2.5f, 0.875f, -8);
    private static Vector3 T2RightLocalPosition = new Vector3(-2.5f, 0.875f, 8);
    private static Vector3 T2LeftLocalPosition  = new Vector3(2.5f, 0.875f, 8);

    // Inicializa el diccionario PlayerId -> PadelAgentX usando la lista del Inspector
    void Start()
    {
        foreach (PadelAgentX agent in padelAgentsList)
        {
            PlayerId id = agent.playerId;
            padelAgents[id] = agent;
        }
    }

    private PlayerId TeammateOf(PlayerId playerId)
    {
        switch (playerId)
        {
            case PlayerId.T1_1:
                return PlayerId.T1_2;
            case PlayerId.T1_2:
                return PlayerId.T1_1;
            case PlayerId.T2_1:
                return PlayerId.T2_2;
        }
        return PlayerId.T2_1;
    }

    // Recoloca a los cuatro jugadores según quién saca y desde qué lado (Left/Right)
    public void UpdateAgentsPosition(Side serverSide, PlayerId serverPlayerId)
    {
        // Caso: el servidor pertenece al Equipo 1
        if (serverPlayerId == PlayerId.T1_1 || serverPlayerId == PlayerId.T1_2)
        {
            if (serverSide == Side.Right)
            {
                padelAgents[serverPlayerId].transform.localPosition = T1RightLocalPosition;
                padelAgents[TeammateOf(serverPlayerId)].transform.localPosition = T1LeftLocalPosition;
            }
            else if (serverSide == Side.Left)
            {
                padelAgents[serverPlayerId].transform.localPosition = T1LeftLocalPosition;
                padelAgents[TeammateOf(serverPlayerId)].transform.localPosition = T1RightLocalPosition;
            }

            // El equipo 2 se mantiene en su configuración fija
            padelAgents[PlayerId.T2_1].transform.localPosition = T2RightLocalPosition;
            padelAgents[PlayerId.T2_2].transform.localPosition = T2LeftLocalPosition;
        }
        // Caso: el servidor pertenece al Equipo 2
        else
        {
            if (serverSide == Side.Right)
            {
                padelAgents[serverPlayerId].transform.localPosition = T2RightLocalPosition;
                padelAgents[TeammateOf(serverPlayerId)].transform.localPosition = T2LeftLocalPosition;
            }
            else if (serverSide == Side.Left)
            {
                padelAgents[serverPlayerId].transform.localPosition = T2LeftLocalPosition;
                padelAgents[TeammateOf(serverPlayerId)].transform.localPosition = T2RightLocalPosition;
            }

            // El equipo 1 se mantiene en su configuración fija
            padelAgents[PlayerId.T1_1].transform.localPosition = T1RightLocalPosition;
            padelAgents[PlayerId.T1_2].transform.localPosition = T1LeftLocalPosition;
        }
    }

    public void AllowPlayersMovement()
    {
        foreach (PadelAgentX player in padelAgents.Values)
        {
            player.StartMoving();
        }
    }

    public void StopPlayersMovement()
    {
        foreach (PadelAgentX player in padelAgents.Values)
        {
            player.StopMoving();
        }
    }

    // Termina el episodio de todos los agentes simultáneamente
    public void EndAgentsEpisodes()
    {
        foreach (PadelAgentX player in padelAgents.Values)
        {
            player.EndEpisode();
        }
    }

    // Añade una recompensa a todos los jugadores de un mismo equipo
    public void AddTeamRewards(Team team, float reward)
    {
        foreach (PadelAgentX player in padelAgents.Values)
        {
            if (player.team == team)
            {
                player.AddReward(reward);
            }
        }
    }

    // Devuelve el PlayerId del jugador más cercano a una posición dada en el plano XZ
    public PlayerId GetNearestPlayerToPosition(Vector2 position)
    {
        Vector3 baseLocalPos = padelAgents[PlayerId.T1_1].gameObject.transform.localPosition;
        Vector2 nearestPlayerLocalPosition = new Vector2(baseLocalPos.x, baseLocalPos.z);
        PlayerId nearestPlayerId = PlayerId.T1_1;

        foreach (PadelAgentX player in padelAgents.Values)
        {
            Vector3 localPos = player.gameObject.transform.localPosition;
            Vector2 currentPlayerLocalPosition = new Vector2(localPos.x, localPos.z);

            if (Vector2.Distance(position, currentPlayerLocalPosition) <
                Vector2.Distance(position, nearestPlayerLocalPosition))
            {
                nearestPlayerLocalPosition = currentPlayerLocalPosition;
                nearestPlayerId = player.playerId;
            }
        }

        return nearestPlayerId;
    }

    public IEnumerable<PadelAgentX> GetAllAgents()
    {
        return padelAgentsList;
    }

}
