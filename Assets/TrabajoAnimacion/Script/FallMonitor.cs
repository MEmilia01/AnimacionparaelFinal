using System;
using UnityEngine;

[RequireComponent(typeof(PlayerController))]
[RequireComponent(typeof(PlayerStateMachine))]
[RequireComponent(typeof(RagdollController))]
public class FallMonitor : MonoBehaviour
{
    [Header("Ajustes")]
    [Tooltip("Segundos seguidos descendiendo en el aire para activar el ragdoll.")]
    [SerializeField] private float fallTimeToRagdoll = 1f;
    [Tooltip("Velocidad mínima de descenso (m/s) para contar como caída.")]
    [SerializeField] private float minDescendSpeed = 1f;
    [SerializeField] private float groundRayDistance = 0.25f;
    [SerializeField] private LayerMask groundMask = ~0;
    [SerializeField] private bool logEvents = true;

    public float FallTime { get; private set; }
    public event Action FallLimitReached;

    private PlayerController controller;
    private PlayerStateMachine state;
    private RagdollController ragdoll;
    private float lastY;

    private void Awake()
    {
        controller = GetComponent<PlayerController>();
        state = GetComponent<PlayerStateMachine>();
        ragdoll = GetComponent<RagdollController>();
    }

    private void OnEnable() => ResetCounter();

    private void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        float y = transform.position.y;
        float verticalSpeed = (y - lastY) / dt;
        lastY = y;

        bool falling = state.Current == PlayerState.Airborne
                       && verticalSpeed < -minDescendSpeed
                       && !IsGrounded();

        if (!falling)
        {
            FallTime = 0f;
            return;
        }

        FallTime += dt;
        if (FallTime >= fallTimeToRagdoll)
        {
            FallTime = 0f;
            if (logEvents) Debug.Log("[FallMonitor] Caída larga: activando ragdoll.", this);
            FallLimitReached?.Invoke();
            ragdoll.EnableRagdoll();
        }
    }

    private bool IsGrounded()
    {
        if (controller.Controller.enabled && controller.Controller.isGrounded) return true;

        Vector3 origin = transform.position + Vector3.up * 0.1f;
        var hits = Physics.RaycastAll(origin, Vector3.down, groundRayDistance + 0.1f,
                                      groundMask, QueryTriggerInteraction.Ignore);
        foreach (var h in hits)
            if (!h.transform.IsChildOf(transform)) return true;   // ignora al propio jugador
        return false;
    }

    public void ResetCounter()
    {
        FallTime = 0f;
        lastY = transform.position.y;
    }
}