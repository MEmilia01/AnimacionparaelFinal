using System;
using UnityEngine;


public enum PlayerState
{
    Grounded,   
    Airborne,   
    Hanging,    
    Climbing,   
    PickingUp,  
    Ragdoll,    
    Recovering  
}

public class PlayerStateMachine : MonoBehaviour
{
    [SerializeField] private PlayerState initialState = PlayerState.Grounded;

    public PlayerState Current { get; private set; }
    public PlayerState Previous { get; private set; }

    public float TimeInState => Time.time - stateStartTime;

    public event Action<PlayerState, PlayerState> OnStateChanged;

    private float stateStartTime;

    private void Awake()
    {
        Current = initialState;
        Previous = initialState;
        stateStartTime = Time.time;
    }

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

   
    public bool CanMoveFreely =>
        Current == PlayerState.Grounded || Current == PlayerState.Airborne;

    public bool CanJump => Current == PlayerState.Grounded;

    public bool CanGrabLedge => Current == PlayerState.Airborne;

    public bool IsFallCountAllowed => Current == PlayerState.Airborne;
}