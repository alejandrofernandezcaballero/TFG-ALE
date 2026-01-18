using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class ServeControllerX : MonoBehaviour
{
    // Lado desde el que se saca (Left/Right)
    private Side serverSide;
    // Equipo que saca (T1/T2)
    private Team serverTeam;
    // Jugador concreto que saca (T1_1, T1_2, T2_1, T2_2)
    private PlayerId serverPlayerId;

    // Flags de control del ciclo de saque
    private bool hasToServe;
    private bool hasToBounce;

    // Referencia al controlador del entorno
    public EnvironmentControllerX environmentController;

    // Start is called before the first frame update
    void Start()
    {
        // Primer punto:
        // - hay que sacar
        // - antes hay que hacer el bote de servicio
        hasToServe = true;
        hasToBounce = true;

        // Empieza sacando T1_1 desde el lado derecho
        serverSide = Side.Right;
        serverTeam = Team.T1;
        serverPlayerId = PlayerId.T1_1;
    }

    // Update is called once per frame
    void Update()
    {
        if (environmentController == null) return;

        if (hasToServe)
        {
            if (hasToBounce)
            {
                // Provocar el bote inicial del servicio
                environmentController.BounceOnService();
                hasToBounce = false;
            }
            else
            {
                // Una vez hecho el bote de servicio, esperamos a que
                // BallControllerX diga que se puede sacar
                if (environmentController.BallCanBeServed())
                {
                    Vector3 force = CalculateServingForce();

                    // ✅ IMPORTANTE PARA LOGS: mantener el PlayerId del sacador
                    environmentController.ServeBall(serverTeam, serverSide, force, serverPlayerId);

                    hasToServe = false;
                }
            }
        }
    }

    // Calcula la fuerza del saque usando la misma física que los golpes normales
    private Vector3 CalculateServingForce()
    {
        int zGrid = 2;
        int xGrid = -1;

        // Selecciona una columna objetivo en la mitad contraria según el lado de saque
        switch (serverSide)
        {
            case Side.Left:
                xGrid = 3;
                break;
            case Side.Right:
                xGrid = 1;
                break;
        }

        // yMax = 2, golpe "plano" (aquí se pasa (int)Efecto.Plano como último parámetro)
        return environmentController.CalculateForce(serverTeam, 2, xGrid, zGrid, (int)BallControllerX.Efecto.Plano);
    }

    // Alterna lado de saque Left <-> Right
    public void SwitchServerSide()
    {
        switch (serverSide)
        {
            case Side.Left:
                serverSide = Side.Right;
                break;
            case Side.Right:
                serverSide = Side.Left;
                break;
        }
    }

    // Actualiza explícitamente el lado de saque
    public void UpdateServerSide(Side side)
    {
        serverSide = side;
    }

    // Cambia el equipo que saca (T1 <-> T2)
    public void SwitchServerTeam()
    {
        switch (serverTeam)
        {
            case Team.T1:
                serverTeam = Team.T2;
                break;
            case Team.T2:
                serverTeam = Team.T1;
                break;
        }
    }

    // Cambia el jugador que saca según el PlayerId actual
    public void SwitchServerPlayer()
    {
        switch (serverPlayerId)
        {
            case PlayerId.T1_1:
                serverPlayerId = PlayerId.T2_1;
                break;
            case PlayerId.T1_2:
                serverPlayerId = PlayerId.T2_2;
                break;
            case PlayerId.T2_1:
                serverPlayerId = PlayerId.T1_2;
                break;
            case PlayerId.T2_2:
                serverPlayerId = PlayerId.T1_1;
                break;
        }
    }

    // Lo usa EnvironmentControllerX al resetear la escena
    public void SetHasToServe(bool hasToServe)
    {
        this.hasToServe = hasToServe;
    }

    public void SetHasToBounce(bool hasToBounce)
    {
        this.hasToBounce = hasToBounce;
    }

    public Team GetServerTeam() { return serverTeam; }

    public Side GetServerSide() { return serverSide; }

    public PlayerId GetServerPlayerId() { return serverPlayerId; }
}
