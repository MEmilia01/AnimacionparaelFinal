using UnityEngine;

/// <summary>
/// Traduce el estado del personaje a parámetros del Animator.
/// Es el ÚNICO script que debería escribir parámetros del Animator
/// (más adelante añadirás aquí los de cornisa, tablet y ragdoll).
///
/// Parámetros que debe tener el Animator Controller:
///   Speed             (float)
///   IsGrounded        (bool)
///   VerticalVelocity  (float)
///   Jump              (trigger)
/// </summary>
[RequireComponent(typeof(PlayerController))]
[RequireComponent(typeof(PlayerStateMachine))]
public class PlayerAnimatorBridge : MonoBehaviour
{
    [SerializeField] private Animator animator;

    [Tooltip("Suavizado del parámetro Speed (segundos).")]
    [SerializeField] private float speedDampTime = 0.1f;

    [Tooltip("Tiempo en el aire antes de pasar a la animación de caída. Evita parpadeos en escalones.")]
    [SerializeField] private float fallAnimationDelay = 0.1f;

    private static readonly int SpeedHash = Animator.StringToHash("Speed");
    private static readonly int IsGroundedHash = Animator.StringToHash("IsGrounded");
    private static readonly int VerticalVelocityHash = Animator.StringToHash("VerticalVelocity");
    private static readonly int JumpHash = Animator.StringToHash("Jump");

    private PlayerController controller;
    private PlayerStateMachine state;
    private float airTime;

    public Animator Animator => animator;

    private void Awake()
    {
        controller = GetComponent<PlayerController>();
        state = GetComponent<PlayerStateMachine>();

        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        // El movimiento lo hace el CharacterController, no las animaciones.
        animator.applyRootMotion = false;
    }

    private void OnEnable()
    {
        controller.OnJumped += HandleJumped;
    }

    private void OnDisable()
    {
        controller.OnJumped -= HandleJumped;
    }

    private void Update()
    {
        if (animator == null || !animator.enabled) return;

        // Solo la locomoción usa Speed: en otros estados lo mantenemos a 0.
        float speed = state.CanMoveFreely ? controller.RealHorizontalSpeed : 0f;
        animator.SetFloat(SpeedHash, speed, speedDampTime, Time.deltaTime);

        // IsGrounded con un pequeño retardo al salir del suelo.
        if (controller.IsGrounded) airTime = 0f;
        else airTime += Time.deltaTime;

        animator.SetBool(IsGroundedHash, airTime < fallAnimationDelay);
        animator.SetFloat(VerticalVelocityHash, controller.VerticalVelocity);
    }

    private void HandleJumped()
    {
        // Al saltar, IsGrounded debe pasar a false inmediatamente.
        airTime = fallAnimationDelay;
        animator.ResetTrigger(JumpHash);
        animator.SetTrigger(JumpHash);
    }

    // ---------- API para otros scripts ----------

    public void SetAnimatorEnabled(bool value)
    {
        animator.enabled = value;
    }
}