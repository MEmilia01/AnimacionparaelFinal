using System.Collections.Generic;
using UnityEngine;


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

    private static readonly int SpeedHash = Animator.StringToHash("Speed");
    private static readonly int IsGroundedHash = Animator.StringToHash("IsGrounded");
    private static readonly int VerticalVelocityHash = Animator.StringToHash("VerticalVelocity");
    private static readonly int JumpHash = Animator.StringToHash("Jump");

    private static readonly int IsHangingHash = Animator.StringToHash("IsHanging");
    private static readonly int ShimmyXHash = Animator.StringToHash("ShimmyX");
    private static readonly int ClimbHash = Animator.StringToHash("Climb");

    private static readonly int PickUpHash = Animator.StringToHash("PickUp");
    private static readonly int IsReadingHash = Animator.StringToHash("IsReading");

    private PlayerController controller;
    private PlayerStateMachine state;
    private float airTime;

    private readonly HashSet<int> availableParams = new HashSet<int>();
    private readonly HashSet<int> warnedParams = new HashSet<int>();
    private int upperBodyLayer = -1;

    public Animator Animator => animator;

    public float CurrentShimmy =>
        animator != null && availableParams.Contains(ShimmyXHash) ? animator.GetFloat(ShimmyXHash) : 0f;

    private void Awake()
    {
        controller = GetComponent<PlayerController>();
        state = GetComponent<PlayerStateMachine>();

        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        animator.applyRootMotion = false;

        if (animator.runtimeAnimatorController != null)
        {
            foreach (AnimatorControllerParameter p in animator.parameters)
                availableParams.Add(p.nameHash);

            upperBodyLayer = animator.GetLayerIndex(upperBodyLayerName);
            ReportMissingSetup();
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

        float speed = state.CanMoveFreely ? controller.RealHorizontalSpeed : 0f;
        animator.SetFloat(SpeedHash, speed, speedDampTime, Time.deltaTime);

        bool onGround = controller.IsGrounded
                        || state.Current == PlayerState.PickingUp
                        || state.Current == PlayerState.Recovering;

        if (onGround) airTime = 0f;
        else airTime += Time.deltaTime;

        animator.SetBool(IsGroundedHash, airTime < fallAnimationDelay);
        animator.SetFloat(VerticalVelocityHash, controller.VerticalVelocity);
    }

    private void HandleJumped()
    {
        airTime = fallAnimationDelay;
        animator.ResetTrigger(JumpHash);
        animator.SetTrigger(JumpHash);
    }


    public void SetAnimatorEnabled(bool value)
    {
        animator.enabled = value;
    }


    public void SetHanging(bool value)
    {
        if (Has(IsHangingHash, "IsHanging")) animator.SetBool(IsHangingHash, value);
    }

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

    public bool CrossFadeToState(string stateName, float fadeSeconds)
    {
        if (animator == null || !animator.enabled) return false;

        int hash = Animator.StringToHash(stateName);
        if (!animator.HasState(0, hash))
        {
            if (warnedParams.Add(hash))
            {
                Debug.LogWarning($"[PlayerAnimatorBridge] No existe el estado '{stateName}' en la capa base del Animator. " +
                                 "Comprueba que se llama exactamente así.", this);
            }
            return false;
        }

        animator.CrossFadeInFixedTime(hash, fadeSeconds, 0);
        return true;
    }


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

    public void SetUpperBodyWeight(float weight)
    {
        if (upperBodyLayer < 0) return;   // ya se avisó en ReportMissingSetup()

        animator.SetLayerWeight(upperBodyLayer, Mathf.Clamp01(weight));
    }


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

    private void ReportMissingSetup()
    {
        var missing = new List<string>();

        string[] expected = { "IsHanging", "ShimmyX", "Climb", "PickUp", "IsReading" };
        foreach (string paramName in expected)
        {
            if (!availableParams.Contains(Animator.StringToHash(paramName)))
                missing.Add("parámetro '" + paramName + "'");
        }

        if (upperBodyLayer < 0)
            missing.Add("layer '" + upperBodyLayerName + "'");

        if (missing.Count > 0)
        {
            Debug.LogWarning("[PlayerAnimatorBridge] Al Animator Controller le falta: " + string.Join(", ", missing) +
                             ". Las animaciones que dependen de eso no se reproducirán. " +
                             "(Es el único aviso: no se repite.)", this);
        }
    }


    private bool Has(int hash, string paramName)
    {
        return availableParams.Contains(hash);
    }
}