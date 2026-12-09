using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Traduce el estado del personaje a parámetros del Animator.
/// Es el ÚNICO script que escribe parámetros del Animator: el resto de scripts
/// (cornisa, tablet, ragdoll...) llaman a los métodos públicos de aquí.
///
/// Parámetros del Animator Controller:
///   Locomoción: Speed (float), IsGrounded (bool), VerticalVelocity (float), Jump (trigger)
///   Cornisa:    IsHanging (bool), ShimmyX (float), Climb (trigger)
///   Tablet:     PickUp (trigger), IsReading (bool)
///
/// Capa extra (tablet): una layer llamada "UpperBody" con un Avatar Mask de tren superior.
///
/// Si falta algún parámetro nuevo, avisa UNA vez por consola y sigue funcionando.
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

    [Tooltip("Suavizado de ShimmyX al desplazarse por la cornisa (segundos).")]
    [SerializeField] private float shimmyDampTime = 0.1f;

    [Tooltip("Nombre de la layer del tren superior (la de la tablet).")]
    [SerializeField] private string upperBodyLayerName = "UpperBody";

    // Locomoción
    private static readonly int SpeedHash = Animator.StringToHash("Speed");
    private static readonly int IsGroundedHash = Animator.StringToHash("IsGrounded");
    private static readonly int VerticalVelocityHash = Animator.StringToHash("VerticalVelocity");
    private static readonly int JumpHash = Animator.StringToHash("Jump");

    // Cornisa
    private static readonly int IsHangingHash = Animator.StringToHash("IsHanging");
    private static readonly int ShimmyXHash = Animator.StringToHash("ShimmyX");
    private static readonly int ClimbHash = Animator.StringToHash("Climb");

    // Tablet
    private static readonly int PickUpHash = Animator.StringToHash("PickUp");
    private static readonly int IsReadingHash = Animator.StringToHash("IsReading");

    private PlayerController controller;
    private PlayerStateMachine state;
    private float airTime;

    private readonly HashSet<int> availableParams = new HashSet<int>();
    private readonly HashSet<int> warnedParams = new HashSet<int>();
    private int upperBodyLayer = -1;
    private bool warnedLayer;

    public Animator Animator => animator;

    private void Awake()
    {
        controller = GetComponent<PlayerController>();
        state = GetComponent<PlayerStateMachine>();

        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        // El movimiento lo hace el CharacterController, no las animaciones.
        animator.applyRootMotion = false;

        if (animator.runtimeAnimatorController != null)
        {
            foreach (AnimatorControllerParameter p in animator.parameters)
                availableParams.Add(p.nameHash);

            upperBodyLayer = animator.GetLayerIndex(upperBodyLayerName);
        }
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

    // =====================================================================
    //  API para otros scripts
    // =====================================================================

    public void SetAnimatorEnabled(bool value)
    {
        animator.enabled = value;
    }

    // ---------- Cornisa ----------

    public void SetHanging(bool value)
    {
        if (Has(IsHangingHash, "IsHanging")) animator.SetBool(IsHangingHash, value);
    }

    /// <summary>-1 = shimmy a la izquierda, 0 = quieto colgado, 1 = shimmy a la derecha.</summary>
    public void SetShimmy(float x)
    {
        if (Has(ShimmyXHash, "ShimmyX"))
            animator.SetFloat(ShimmyXHash, x, shimmyDampTime, Time.deltaTime);
    }

    public void TriggerClimb()
    {
        if (!Has(ClimbHash, "Climb")) return;
        animator.ResetTrigger(ClimbHash);
        animator.SetTrigger(ClimbHash);
    }

    // ---------- Tablet ----------

    public void TriggerPickUp()
    {
        if (!Has(PickUpHash, "PickUp")) return;
        animator.ResetTrigger(PickUpHash);
        animator.SetTrigger(PickUpHash);
    }

    public void SetReading(bool value)
    {
        if (Has(IsReadingHash, "IsReading")) animator.SetBool(IsReadingHash, value);
    }

    /// <summary>Peso de la layer del tren superior (0 = solo manda la capa base).</summary>
    public void SetUpperBodyWeight(float weight)
    {
        if (upperBodyLayer < 0)
        {
            if (!warnedLayer)
            {
                warnedLayer = true;
                Debug.LogWarning($"[PlayerAnimatorBridge] No existe la layer '{upperBodyLayerName}' en el Animator.", this);
            }
            return;
        }

        animator.SetLayerWeight(upperBodyLayer, Mathf.Clamp01(weight));
    }

    // ---------- Reinicio ----------

    /// <summary>Deja a cero los parámetros de cornisa y tablet (para reinicios y ragdoll).</summary>
    public void ResetExtraParameters()
    {
        if (animator == null) return;

        if (Has(IsHangingHash, "IsHanging")) animator.SetBool(IsHangingHash, false);
        if (Has(ShimmyXHash, "ShimmyX")) animator.SetFloat(ShimmyXHash, 0f);
        if (Has(IsReadingHash, "IsReading")) animator.SetBool(IsReadingHash, false);
        if (Has(ClimbHash, "Climb")) animator.ResetTrigger(ClimbHash);
        if (Has(PickUpHash, "PickUp")) animator.ResetTrigger(PickUpHash);
        if (upperBodyLayer >= 0) animator.SetLayerWeight(upperBodyLayer, 0f);
    }

    // ---------- Utilidades ----------

    private bool Has(int hash, string paramName)
    {
        if (availableParams.Contains(hash)) return true;

        if (warnedParams.Add(hash))
        {
            Debug.LogWarning($"[PlayerAnimatorBridge] Falta el parámetro '{paramName}' en el Animator Controller.", this);
        }
        return false;
    }
}