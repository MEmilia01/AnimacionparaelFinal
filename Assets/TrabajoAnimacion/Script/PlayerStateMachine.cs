using System;
using UnityEngine;

/// <summary>
/// Estados en los que puede estar el personaje. Se irán usando conforme
/// añadas cornisas, tablet y ragdoll. Ahora mismo solo se usan
/// Grounded y Airborne.
/// </summary>
public enum PlayerState
{
    Grounded,   // En el suelo: andar, correr, saltar
    Airborne,   // En el aire (salto o caída)
    Hanging,    // Colgado de una cornisa (reposo y shimmy)
    Climbing,   // Terminando de subir la cornisa
    PickingUp,  // Recogiendo la tablet
    Ragdoll,    // Simulación física
    Recovering  // Levantándose tras el ragdoll
}

/// <summary>
/// Guarda el estado actual del personaje y avisa cuando cambia.
/// No mueve nada: solo es la "fuente de verdad" que consultan
/// el resto de scripts (PlayerController, Animator, cornisas, ragdoll...).
/// </summary>
public class PlayerStateMachine : MonoBehaviour
{
    [SerializeField] private PlayerState initialState = PlayerState.Grounded;

    public PlayerState Current { get; private set; }
    public PlayerState Previous { get; private set; }

    /// <summary>Segundos que lleva en el estado actual.</summary>
    public float TimeInState => Time.time - stateStartTime;

    /// <summary>Se lanza al cambiar de estado: (estadoAnterior, estadoNuevo).</summary>
    public event Action<PlayerState, PlayerState> OnStateChanged;

    private float stateStartTime;

    private void Awake()
    {
        Current = initialState;
        Previous = initialState;
        stateStartTime = Time.time;
    }

    /// <summary>Cambia de estado. Devuelve false si ya estaba en ese estado.</summary>
    public bool SetState(PlayerState next)
    {
        if (next == Current) return false;

        Previous = Current;
        Current = next;
        stateStartTime = Time.time;
        OnStateChanged?.Invoke(Previous, Current);
        return true;
    }

    public bool Is(PlayerState state) => Current == state;

    // ---------- Permisos: cada script pregunta aquí qué está permitido ----------

    /// <summary>El PlayerController solo mueve al personaje en estos estados.</summary>
    public bool CanMoveFreely =>
        Current == PlayerState.Grounded || Current == PlayerState.Airborne;

    /// <summary>Solo se puede saltar desde el suelo.</summary>
    public bool CanJump => Current == PlayerState.Grounded;

    /// <summary>Solo se puede agarrar una cornisa desde el aire (lo usarás en el LedgeDetector).</summary>
    public bool CanGrabLedge => Current == PlayerState.Airborne;

    /// <summary>Estados en los que NO hay que contar tiempo de caída para el ragdoll.</summary>
    public bool IsFallCountAllowed => Current == PlayerState.Airborne;
}