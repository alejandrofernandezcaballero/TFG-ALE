using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

public class ScoreControllerX : MonoBehaviour
{
    // CONTADORES DE PUNTOS
    public int T1Points, T2Points, T1ConsecutivePoints, T2ConsecutivePoints;

    //REFERENCIAS
    public EnvironmentControllerX environmentController;

    public TextMeshProUGUI ScoreText;

    void Start()
    {
        // Inicializamos todos los contadores a 0
        T1Points = 0;
        T2Points = 0;
        T1ConsecutivePoints = 0;
        T2ConsecutivePoints = 0;
    }

    void DisplayScore()
    {
        if (environmentController.environmentId != 0) return;

        if (!(T1Points == 40 && T2Points == 40))
        {
            ScoreText.text = $"[T1] {T1Points} - {T2Points} [T2]";
        }
        else
        {
            ScoreText.text = $"[T1] {T1ConsecutivePoints} ({T1Points}) - ({T2Points}) {T2ConsecutivePoints} [T2]";
        }
    }

    public void Update()
    {
        DisplayScore();
    }

    // LOGICA AL GANAR UN PUNTO
    public void GivePoint(Team team)
    {
        switch (team)
        {
            case Team.T1:
                // Progresión típica de tenis: 0 -> 15 -> 30 -> 40
                if (T1Points == 0) T1Points = 15;
                else if (T1Points == 15) T1Points = 30;
                else if (T1Points == 30) T1Points = 40;
                else
                {
                    // Si T1 ya está en 40
                    if (T2Points != 40)
                    {
                        // T2 no está a 40 -> juego directo para T1
                        GiveGame(Team.T1);
                        return;
                    }
                    else
                    {
                        // Deuce: ambos a 40, gestionamos ventaja por puntos consecutivos
                        if (T2ConsecutivePoints == 0)
                        {
                            // Si T2 no tenía ventaja, T1 gana una ventaja
                            T1ConsecutivePoints += 1;
                        }
                        else
                        {
                            // Si T2 tenía ventaja, se la quitamos
                            T2ConsecutivePoints = 0;
                        }

                        // Si T1 acumula 2 puntos consecutivos desde deuce -> juego para T1
                        if (T1ConsecutivePoints == 2)
                        {
                            GiveGame(Team.T1);
                            return;
                        }
                    }
                }
                break;

            case Team.T2:
                // Progresión típica de tenis: 0 -> 15 -> 30 -> 40
                if (T2Points == 0) T2Points = 15;
                else if (T2Points == 15) T2Points = 30;
                else if (T2Points == 30) T2Points = 40;
                else
                {
                    // Si T2 ya está en 40
                    if (T1Points != 40)
                    {
                        // T1 no está a 40 -> juego directo para T2
                        GiveGame(Team.T2);
                        return;
                    }
                    else
                    {
                        // Deuce: ambos a 40, gestionamos ventaja
                        if (T1ConsecutivePoints == 0)
                        {
                            // T1 no tenía ventaja -> T2 gana una ventaja
                            T2ConsecutivePoints += 1;
                        }
                        else
                        {
                            // T1 tenía ventaja -> se la quitamos
                            T1ConsecutivePoints = 0;
                        }

                        // Si T2 acumula 2 puntos consecutivos desde deuce -> juego para T2
                        if (T2ConsecutivePoints == 2)
                        {
                            GiveGame(Team.T2);
                            return;
                        }
                    }
                }
                break;
        }

        // Alternamos el equipo y el jugador que saca

        environmentController.SwitchServerSide();
        environmentController.ResetScene();
    }

    // LOGICA AL GANAR UN JUEGO
    public void GiveGame(Team team)
    {
        // Seteamos el lado del saque a la derecha
        environmentController.UpdateServerSide(Side.Right);

        // Se alterna el equipo que saca y el jugador que saca
        environmentController.SwitchServerTeam();
        environmentController.SwitchServerPlayer();

        // Reseteamos puntos y contadores de ventaja
        T1Points = 0;
        T2Points = 0;
        T1ConsecutivePoints = 0;
        T2ConsecutivePoints = 0;

        // Reseteamos la escena para preparar el siguiente punto del nuevo juego
        environmentController.ResetScene();
    }
}
