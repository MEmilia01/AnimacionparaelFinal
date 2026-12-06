using System;
using UnityEngine;
using UnityEngine.Playables;

/// <summary>
/// Movimiento del personaje con CharacterController:
/// andar, correr, gravedad y salto de altura variable.
/// Solo actúa cuando el estado es Grounded o Airborne; en el resto de
/// estados (cornisa, tablet, ragdoll...) otros scripts toman el control.
/// </summary>
[RequireComponent(typeof(CharacterController))]
[RequireComponent(typeof(PlayerStateMachine))]
public class PlayerController : MonoBehaviour
{
    [Header("Movimiento (m/s)")]
    [SerializeField] private float walkSpeed = 1.6f;
    [SerializeField] private float runSpeed = 5f;
    [SerializeField] private float acceleration = 20f;
    [SerializeField] private float deceleration = 30f;
    [SerializeField, Range(0f, 1f)] private float airControl = 0.4f;
    [SerializeField] private float rotationSpeed = 540f; // grados/segundo

    [Header("Gravedad")]
    [SerializeField] private float gravity = -20f;
    [SerializeField] private float groundedStickForce = -2f; // mantiene pegado al suelo
    [SerializeField] private float maxFallSpeed = -40f;

    [Header("Salto variable")]
    [Tooltip("Velocidad vertical inicial al saltar.")]
    [SerializeField] private float jumpVelocity = 6f;
    [Tooltip("Tiempo máximo que mantener el botón sigue aumentando la altura.")]
    [SerializeField] private float maxJumpHoldTime = 0.25f;
    [Tooltip("Multiplicador de gravedad mientras se mantiene el botón (menor = sube más).")]
    [SerializeField] private float holdGravityMultiplier = 0.5f;
    [Tooltip("Multiplicador de gravedad si se suelta el botón subiendo (salto corto).")]
    [SerializeField] private float releaseGravityMultiplier = 2.5f;

    [Header("Referencias")]
    [Tooltip("Si se deja vacío usa la cámara con tag MainCamera.")]
    [SerializeField] private Transform cameraTransform;

    // ---------- Estado público (lo leen el Animator Bridge y otros scripts) ----------

    /// <summary>Velocidad horizontal REAL (m/s), medida del CharacterController.</summary>
    public float RealHorizontalSpeed { get; private set; }

    /// <summary>Velocidad vertical que está aplicando el script.</summary>
    public float VerticalVelocity => verticalVelocity;

    /// <summary>True si el estado actual es Grounded.</summary>
    public bool IsGrounded => state.Current == PlayerState.Grounded;

    public Vector2 MoveInput => moveInput;
    public bool RunHeld => runHeld;
    public float WalkSpeed => walkSpeed;
    public float RunSpeed => runSpeed;
    public CharacterController Controller => controller;

    public event Action OnJumped;
    public event Action OnLanded;

    // ---------- Privado ----------

    private CharacterController controller;
    private PlayerStateMachine state;

    private Vector3 horizontalVelocity;
    private float verticalVelocity;

    private Vector2 moveInput;
    private bool runHeld;
    private bool jumpPressed;
    private bool jumpHeld;

    private bool isJumping;      // estamos en la fase de ascenso de un salto
    private bool jumpCut;        // el jugador soltó el botón durante el ascenso
    private float jumpHoldTimer;

    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        state = GetComponent<PlayerStateMachine>();
        verticalVelocity = groundedStickForce;
    }

    private void Update()
    {
        ReadInput();

        // Si otro sistema controla al personaje, no hacemos nada.
        if (!controller.enabled || !state.CanMoveFreely)
        {
            RealHorizontalSpeed = 0f;
            return;
        }

        float dt = Time.deltaTime;

        TryJump();
        UpdateHorizontal(dt);
        UpdateVertical(dt);

        Vector3 motion = horizontalVelocity + Vector3.up * verticalVelocity;
        CollisionFlags flags = controller.Move(motion * dt);

        // Golpe de cabeza: cortar el ascenso.
        if ((flags & CollisionFlags.Above) != 0 && verticalVelocity > 0f)
            verticalVelocity = 0f;

        SyncGroundState();

        // Velocidad real: si choca contra una pared será ~0.
        Vector3 v = controller.velocity;
        RealHorizontalSpeed = new Vector3(v.x, 0f, v.z).magnitude;
    }

    // ---------- Entrada (provisional: después la sustituirás por PlayerInput) ----------

    private void ReadInput()
    {
        moveInput = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
        moveInput = Vector2.ClampMagnitude(moveInput, 1f);
        runHeld = Input.GetKey(KeyCode.LeftShift);
        jumpPressed = Input.GetButtonDown("Jump");
        jumpHeld = Input.GetButton("Jump");
    }

    // ---------- Salto ----------

    private void TryJump()
    {
        // Solo se salta si el estado lo permite (suelo).
        if (!jumpPressed || !state.CanJump) return;

        verticalVelocity = jumpVelocity;
        isJumping = true;
        jumpCut = false;
        jumpHoldTimer = 0f;

        state.SetState(PlayerState.Airborne);
        OnJumped?.Invoke();
    }

    // ---------- Movimiento horizontal ----------

    private void UpdateHorizontal(float dt)
    {
        Vector3 desired = GetCameraRelativeDirection();
        float targetSpeed = runHeld ? runSpeed : walkSpeed;
        Vector3 target = desired * targetSpeed;

        bool grounded = state.Current == PlayerState.Grounded;
        float rate;
        if (grounded)
            rate = desired.sqrMagnitude > 0.0001f ? acceleration : deceleration;
        else
            rate = acceleration * airControl;

        horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, target, rate * dt);

        // Girar hacia la dirección de movimiento.
        if (desired.sqrMagnitude > 0.01f)
        {
            Quaternion look = Quaternion.LookRotation(desired, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, look, rotationSpeed * dt);
        }
    }

    private Vector3 GetCameraRelativeDirection()
    {
        if (cameraTransform == null && Camera.main != null)
            cameraTransform = Camera.main.transform;

        Vector3 forward = Vector3.forward;
        Vector3 right = Vector3.right;

        if (cameraTransform != null)
        {
            forward = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized;
            right = Vector3.Cross(Vector3.up, forward);
        }

        return forward * moveInput.y + right * moveInput.x; // magnitud <= 1
    }

    // ---------- Gravedad y salto variable ----------

    private void UpdateVertical(float dt)
    {
        if (state.Current == PlayerState.Grounded)
        {
            verticalVelocity = groundedStickForce;
            isJumping = false;
            return;
        }

        float multiplier = 1f;

        if (isJumping && verticalVelocity > 0f)
        {
            if (!jumpHeld) jumpCut = true;

            if (jumpCut)
            {
                multiplier = releaseGravityMultiplier;      // salto corto
            }
            else if (jumpHoldTimer < maxJumpHoldTime)
            {
                jumpHoldTimer += dt;
                multiplier = holdGravityMultiplier;         // sigue subiendo
            }
        }
        else
        {
            isJumping = false;
        }

        verticalVelocity += gravity * multiplier * dt;
        verticalVelocity = Mathf.Max(verticalVelocity, maxFallSpeed);
    }

    // ---------- Suelo <-> aire ----------

    private void SyncGroundState()
    {
        bool grounded = controller.isGrounded;

        if (grounded && state.Current == PlayerState.Airborne && verticalVelocity <= 0f)
        {
            verticalVelocity = groundedStickForce;
            isJumping = false;
            state.SetState(PlayerState.Grounded);
            OnLanded?.Invoke();
        }
        else if (!grounded && state.Current == PlayerState.Grounded)
        {
            // Salimos de un borde sin saltar.
            state.SetState(PlayerState.Airborne);
        }
    }

    // ---------- API para otros scripts (cornisa, ragdoll, reinicio...) ----------

    /// <summary>
    /// Borra velocidades, entradas y flags de salto pendientes.
    /// Llamar al devolver el control (soltar cornisa, terminar recuperación, reinicio).
    /// </summary>
    public void ResetMotion()
    {
        horizontalVelocity = Vector3.zero;
        verticalVelocity = groundedStickForce;
        isJumping = false;
        jumpCut = false;
        jumpHoldTimer = 0f;

        moveInput = Vector2.zero;
        runHeld = false;
        jumpPressed = false;
        jumpHeld = false;
        RealHorizontalSpeed = 0f;
    }

    /// <summary>Activa/desactiva el CharacterController limpiando el movimiento.</summary>
    public void SetControllerEnabled(bool enabled)
    {
        controller.enabled = enabled;
        ResetMotion();
    }

    /// <summary>Coloca al personaje sin que el CharacterController lo bloquee.</summary>
    public void TeleportTo(Vector3 position, Quaternion rotation)
    {
        bool wasEnabled = controller.enabled;
        controller.enabled = false;
        transform.SetPositionAndRotation(position, rotation);
        controller.enabled = wasEnabled;
        ResetMotion();
    }
}
