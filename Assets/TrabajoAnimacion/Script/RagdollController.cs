using System;
using System.Collections.Generic;
using UnityEngine;


[RequireComponent(typeof(PlayerController))]
[RequireComponent(typeof(PlayerStateMachine))]
[RequireComponent(typeof(PlayerInputReader))]
[RequireComponent(typeof(PlayerAnimatorBridge))]
public class RagdollController : MonoBehaviour
{
    [Header("Referencias")]
    [Tooltip("Objeto que contiene el esqueleto y el Animator (Model). Si se deja vacío se usa el del Animator.")]
    [SerializeField] private Transform modelRoot;
    [Tooltip("Rigidbody de la cadera (mixamorig:Hips). Si se deja vacío se busca solo.")]
    [SerializeField] private Rigidbody hips;
    [Tooltip("Componentes que hay que apagar mientras dura el ragdoll. Arrastra aquí el RigBuilder del Model.")]
    [SerializeField] private Behaviour[] disableWhileRagdoll;

    [Header("Ajuste de cuerpos y joints")]
    [Tooltip("Aplica los valores de abajo a todos los cuerpos y joints al empezar.")]
    [SerializeField] private bool autoConfigureBodies = true;
    [SerializeField] private float linearDamping = 0.05f;
    [SerializeField] private float angularDamping = 0.5f;
    [SerializeField] private int solverIterations = 12;
    [SerializeField] private int solverVelocityIterations = 4;
    [SerializeField] private float maxAngularVelocity = 20f;
    [Tooltip("Evita que los joints se estiren o se separen.")]
    [SerializeField] private bool enableJointProjection = true;

    [Header("Al activarse")]
    [Tooltip("Los cuerpos arrancan con la velocidad que llevaba el personaje.")]
    [SerializeField] private bool inheritVelocity = true;
    [SerializeField] private float maxInheritedSpeed = 25f;

    [Header("Depuración")]
    [Tooltip("Activa el ragdoll; si ya está activo, hace una restauración rápida. Se puede poner en None.")]
    [SerializeField] private KeyCode debugKey = KeyCode.R;
    [SerializeField] private bool logEvents = true;


    public bool IsRagdoll => state.Current == PlayerState.Ragdoll;
    public Rigidbody Hips => hips;
    public IReadOnlyList<Rigidbody> Bodies => bodies;

    public event Action OnRagdollEnabled;
    public event Action OnRagdollDisabled;


    private PlayerController controller;
    private PlayerStateMachine state;
    private PlayerInputReader input;
    private PlayerAnimatorBridge bridge;
    private LedgeController ledge;            
    private TabletPickupController pickup;    

    private readonly List<Rigidbody> bodies = new List<Rigidbody>();
    private readonly List<Collider> colliders = new List<Collider>();
    private Vector3 lastVelocity;

    private void Awake()
    {
        controller = GetComponent<PlayerController>();
        state = GetComponent<PlayerStateMachine>();
        input = GetComponent<PlayerInputReader>();
        bridge = GetComponent<PlayerAnimatorBridge>();
        ledge = GetComponent<LedgeController>();
        pickup = GetComponent<TabletPickupController>();

        if (modelRoot == null)
        {
            Animator anim = GetComponentInChildren<Animator>(true);
            modelRoot = anim != null ? anim.transform : transform;
        }

        CollectBodies();
        ConfigureBodies();
        SetPhysics(false, Vector3.zero);   
    }

    private void Update()
    {
        if (controller.Controller.enabled)
            lastVelocity = controller.Controller.velocity;

        if (debugKey != KeyCode.None && Input.GetKeyDown(debugKey))
        {
            if (IsRagdoll) DebugQuickRestore();
            else EnableRagdoll();
        }
    }



    private void CollectBodies()
    {
        bodies.Clear();
        colliders.Clear();

        foreach (Rigidbody rb in modelRoot.GetComponentsInChildren<Rigidbody>(true))
        {
            if (rb.gameObject == gameObject) continue;

            bodies.Add(rb);


            colliders.AddRange(rb.GetComponents<Collider>());
        }

        if (hips == null)
        {
            Animator anim = modelRoot.GetComponent<Animator>();
            Transform hipsBone = anim != null ? anim.GetBoneTransform(HumanBodyBones.Hips) : null;
            if (hipsBone != null) hips = hipsBone.GetComponent<Rigidbody>();
        }

        if (bodies.Count == 0)
        {
            Debug.LogWarning("[RagdollController] No hay Rigidbodies en el esqueleto. " +
                             "Ejecuta el Ragdoll Wizard (GameObject > 3D Object > Ragdoll...) sobre el Model.", this);
        }
    }

    private void ConfigureBodies()
    {
        if (!autoConfigureBodies) return;

        foreach (Rigidbody rb in bodies)
        {
            rb.linearDamping = linearDamping;
            rb.angularDamping = angularDamping;
            rb.solverIterations = solverIterations;
            rb.solverVelocityIterations = solverVelocityIterations;
            rb.maxAngularVelocity = maxAngularVelocity;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

            CharacterJoint joint = rb.GetComponent<CharacterJoint>();
            if (joint != null)
            {
                joint.enableProjection = enableJointProjection;
                joint.enablePreprocessing = false;
            }
        }
    }



    public void EnableRagdoll()
    {
        if (IsRagdoll) return;

        if (bodies.Count == 0)
        {
            Debug.LogWarning("[RagdollController] No se puede activar: no hay cuerpos físicos.", this);
            return;
        }

        if (ledge != null && (state.Current == PlayerState.Hanging || state.Current == PlayerState.Climbing))
            ledge.CancelAndRelease();
        if (pickup != null && pickup.IsBusy)
            pickup.AbortPickup();

        Vector3 velocity = Vector3.zero;
        if (inheritVelocity)
        {
            velocity = controller.Controller.enabled ? controller.Controller.velocity : lastVelocity;
            velocity = Vector3.ClampMagnitude(velocity, maxInheritedSpeed);
        }

        state.SetState(PlayerState.Ragdoll);
        controller.SetControllerEnabled(false);
        input.SetBlocked(true);

        bridge.ResetExtraParameters();
        bridge.SetAnimatorEnabled(false);
        SetBehavioursEnabled(false);

        SetPhysics(true, velocity);

        if (logEvents) Debug.Log($"[RagdollController] Ragdoll activado (velocidad inicial {velocity.magnitude:F1} m/s).", this);
        OnRagdollEnabled?.Invoke();
    }


    public void DisablePhysics()
    {
        SetPhysics(false, Vector3.zero);
    }

    public void RestoreAnimation()
    {
        bridge.SetAnimatorEnabled(true);
        SetBehavioursEnabled(true);
    }

    public void NotifyRagdollFinished()
    {
        OnRagdollDisabled?.Invoke();
    }



    private void SetPhysics(bool on, Vector3 velocity)
    {
        if (on)
        {
            foreach (Collider c in colliders) c.enabled = true;

            foreach (Rigidbody rb in bodies)
            {
                rb.isKinematic = false;
                rb.linearVelocity = velocity;
                rb.angularVelocity = Vector3.zero;
                rb.WakeUp();
            }
        }
        else
        {
            foreach (Rigidbody rb in bodies)
            {
                if (!rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                rb.isKinematic = true;
            }

            foreach (Collider c in colliders) c.enabled = false;
        }
    }

    private void SetBehavioursEnabled(bool value)
    {
        if (disableWhileRagdoll == null) return;
        foreach (Behaviour b in disableWhileRagdoll)
            if (b != null) b.enabled = value;
    }



    private void DebugQuickRestore()
    {
        DisablePhysics();

        Vector3 p = hips != null ? hips.position : transform.position;
        Vector3 ground = p;
        if (Physics.Raycast(p + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 5f, ~0, QueryTriggerInteraction.Ignore))
            ground = hit.point;

        RestoreAnimation();

        controller.TeleportTo(ground + Vector3.up * 0.05f, Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
        controller.SetControllerEnabled(true);
        input.SetBlocked(false);
        state.SetState(PlayerState.Airborne);

        if (logEvents) Debug.Log("[RagdollController] Restauración rápida de depuración.", this);
        OnRagdollDisabled?.Invoke();
    }
}