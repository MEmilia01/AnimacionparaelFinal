using System;
using System.Collections;
using UnityEngine;


[RequireComponent(typeof(PlayerController))]
[RequireComponent(typeof(PlayerStateMachine))]
[RequireComponent(typeof(PlayerInputReader))]
[RequireComponent(typeof(PlayerAnimatorBridge))]
[RequireComponent(typeof(LedgeDetector))]
public class LedgeController : MonoBehaviour
{
    private enum Phase { None, Snapping, Hanging, Climbing }

    [Header("Posición colgado (idle)")]
    [Tooltip("Distancia vertical de las manos a los pies (raíz) con el personaje colgado (m). " +
             "Súbelo para BAJAR al personaje. Con calibración automática solo es el valor inicial.")]
    [SerializeField] private float handsToRoot = 2.0f;
    [Tooltip("Separación horizontal entre la raíz del personaje y la pared (m).")]
    [SerializeField] private float distanceFromWall = 0.35f;
    [Tooltip("Tiempo que tarda en colocarse al agarrarse (s).")]
    [SerializeField] private float snapDuration = 0.2f;
    [Tooltip("Ajuste vertical manual (m) aplicado encima de todo lo demás. Negativo = baja, positivo = sube.")]
    [SerializeField] private float hangHeightOffset = 0f;

    [Header("Calibración automática (opcional)")]
    [Tooltip("Mide dónde están las manos en la animación y recoloca al personaje. " +
             "Si está activada, Hands To Root y Distance From Wall solo son valores iniciales.")]
    [SerializeField] private bool autoCalibrateFromHands = true;
    [SerializeField] private float calibrationDelay = 0.35f;
    [SerializeField] private float wristBelowEdge = 0.05f;
    [SerializeField] private float handsWallGap = 0f;
    [SerializeField] private float calibrationSpeed = 4f;
    [SerializeField] private bool logCalibration = true;
    [Tooltip("Nombre del estado del Animator que contiene el Blend Tree de cornisa.")]
    [SerializeField] private string hangStateName = "Hang";

  
    [Header("Shimmy")]
    [Tooltip("Velocidad lateral por la cornisa (m/s). Ajustar para que las manos no patinen.")]
    [SerializeField] private float shimmySpeed = 0.8f;
    [SerializeField, Range(0f, 0.5f)] private float inputDeadZone = 0.15f;

    [Header("Ajuste manual: SHIMMY (no afecta al idle)")]
    [Tooltip("x = profundidad, y = altura (m). Se aplica en proporción a cuánto se está reproduciendo el shimmy a la IZQUIERDA.")]
    [SerializeField] private Vector2 shimmyLeftOffset = Vector2.zero;
    [Tooltip("x = profundidad, y = altura (m). Se aplica en proporción a cuánto se está reproduciendo el shimmy a la DERECHA.")]
    [SerializeField] private Vector2 shimmyRightOffset = Vector2.zero;

    
    [Header("Subida")]
    [Tooltip("Duración del movimiento de subida (s). Igualar a la duración del clip 'Braced Hang To Crouch'.")]
    [SerializeField] private float climbDuration = 2.0f;
    [Tooltip("Nombre del estado del Animator con el clip de subida. Se fuerza al subir.")]
    [SerializeField] private string climbStateName = "Climb";
    [Tooltip("Fracción de la subida (0-1) a la que termina el movimiento vertical.")]
    [SerializeField, Range(0.1f, 1f)] private float verticalEnd = 0.7f;
    [Tooltip("Fracción de la subida (0-1) a la que empieza el movimiento hacia dentro de la plataforma.")]
    [SerializeField, Range(0f, 0.9f)] private float horizontalStart = 0.65f;

    [Header("Ajuste manual: SUBIDA (no afecta al idle)")]
    [Tooltip("x = profundidad, y = altura (m) al principio de la subida.")]
    [SerializeField] private Vector2 climbOffsetStart = Vector2.zero;
    [Tooltip("x = profundidad, y = altura (m) en el punto medio de la subida.")]
    [SerializeField] private Vector2 climbOffsetMiddle = Vector2.zero;
    [Tooltip("x = profundidad, y = altura (m) al final de la subida.")]
    [SerializeField] private Vector2 climbOffsetEnd = Vector2.zero;
    [Tooltip("Punto (0-1) de la subida donde se aplica el offset Middle.")]
    [SerializeField, Range(0.1f, 0.9f)] private float climbMiddleAt = 0.5f;
    [Tooltip("Segundos de entrada y salida suave de los offsets, para que no haya saltos al empezar ni al terminar.")]
    [SerializeField, Min(0f)] private float climbOffsetBlend = 0.15f;

  
    [Header("Modo de ajuste (para calibrar a mano en Play)")]
    [Tooltip("Mientras cuelgas: congela el movimiento y fuerza la pose de shimmy del valor de abajo.")]
    [SerializeField] private bool shimmyPreview = false;
    [Tooltip("-1 = shimmy a la izquierda al 100 %, 1 = a la derecha al 100 %.")]
    [SerializeField, Range(-1f, 1f)] private float shimmyPreviewValue = 1f;
    [Tooltip("Marca esto ANTES de pulsar Espacio: la subida se queda congelada en el punto del slider " +
             "hasta que lo desmarques.")]
    [SerializeField] private bool climbPreview = false;
    [Tooltip("Punto de la subida (0 = inicio, 1 = final) donde se congela el modo de ajuste.")]
    [SerializeField, Range(0f, 1f)] private float climbPreviewProgress = 0f;


    [Header("Soltarse")]
    [Tooltip("Cuánto se separa de la pared al soltarse (m).")]
    [SerializeField] private float dropPushAway = 0.15f;
    [Tooltip("Tiempo sin poder volver a agarrarse tras soltarse (s).")]
    [SerializeField] private float regrabCooldown = 0.6f;

 
    public bool IsHanging => state.Current == PlayerState.Hanging;
    public Ledge CurrentLedge => ledge;

    public float PositionAlong => t;

    public event Action OnGrabbed;
    public event Action OnReleased;
    public event Action OnClimbFinished;


    private PlayerController controller;
    private PlayerStateMachine state;
    private PlayerInputReader input;
    private PlayerAnimatorBridge bridge;
    private LedgeDetector detector;

    private Phase phase = Phase.None;
    private Ledge ledge;
    private float t;

    private float currentHandsToRoot;
    private float currentDistance;
    private float targetHandsToRoot;
    private float targetDistance;

    private void Awake()
    {
        controller = GetComponent<PlayerController>();
        state = GetComponent<PlayerStateMachine>();
        input = GetComponent<PlayerInputReader>();
        bridge = GetComponent<PlayerAnimatorBridge>();
        detector = GetComponent<LedgeDetector>();
    }

    private void OnEnable()
    {
        detector.OnLedgeDetected += HandleLedgeDetected;
    }

    private void OnDisable()
    {
        detector.OnLedgeDetected -= HandleLedgeDetected;
    }

    private void Update()
    {
        if (phase != Phase.Hanging) return;

        if (input.DropPressed)
        {
            Drop();
            return;
        }

        if (input.ClimbPressed)
        {
            StartCoroutine(ClimbRoutine());
            return;
        }

        UpdateShimmy(Time.deltaTime);
    }



    private void HandleLedgeDetected(LedgeHit hit)
    {
        if (phase != Phase.None || !state.CanGrabLedge) return;
        StartCoroutine(GrabRoutine(hit));
    }

    private IEnumerator GrabRoutine(LedgeHit hit)
    {
        phase = Phase.Snapping;
        ledge = hit.Ledge;
        t = hit.DistanceAlong;

        currentHandsToRoot = targetHandsToRoot = handsToRoot;
        currentDistance = targetDistance = distanceFromWall;

        state.SetState(PlayerState.Hanging);
        controller.SetControllerEnabled(false);

        bridge.SetHanging(true);
        bridge.CrossFadeToState(hangStateName, 0.1f);
        bridge.SetShimmy(0f);

        Vector3 startPos = transform.position;
        Quaternion startRot = transform.rotation;
        Vector3 endPos = HangBasePosition();
        Quaternion endRot = ledge.HangRotation;

        float elapsed = 0f;
        while (elapsed < snapDuration)
        {
            elapsed += Time.deltaTime;
            float k = Mathf.SmoothStep(0f, 1f, elapsed / snapDuration);
            transform.SetPositionAndRotation(
                Vector3.Lerp(startPos, endPos, k),
                Quaternion.Slerp(startRot, endRot, k));
            yield return null;
        }

        transform.SetPositionAndRotation(endPos, endRot);
        phase = Phase.Hanging;
        OnGrabbed?.Invoke();

        if (autoCalibrateFromHands)
            StartCoroutine(CalibrateRoutine());
    }

    private Vector3 HangBasePosition()
    {
        return ledge.GetHangPosition(t, currentHandsToRoot, currentDistance) + Vector3.up * hangHeightOffset;
    }

  

    private IEnumerator CalibrateRoutine()
    {
        yield return new WaitForSeconds(calibrationDelay);

        Animator anim = bridge.Animator;

        float waited = 0f;
        while (phase == Phase.Hanging && anim != null && waited < 1.5f &&
               (anim.IsInTransition(0) || !anim.GetCurrentAnimatorStateInfo(0).IsName(hangStateName)))
        {
            waited += Time.deltaTime;
            yield return null;
        }

        if (phase != Phase.Hanging) yield break;

        if (anim == null || !anim.GetCurrentAnimatorStateInfo(0).IsName(hangStateName))
        {
            Debug.LogWarning($"[LedgeController] El Animator NO está en el estado '{hangStateName}' mientras cuelgas. " +
                             "Revisa las transiciones hacia ese estado y el campo 'Hang State Name'. No se calibra.", this);
            yield break;
        }

        Transform leftHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
        Transform rightHand = anim.GetBoneTransform(HumanBodyBones.RightHand);

        if (leftHand == null || rightHand == null)
        {
            Debug.LogWarning("[LedgeController] No se encuentran los huesos de las manos (¿el Avatar es Humanoid?). " +
                             "Se usan los valores manuales.", this);
            yield break;
        }

        Vector3 rel = (leftHand.position + rightHand.position) * 0.5f - transform.position;
        float up = rel.y;
        float forward = Vector3.Dot(rel, ledge.HangRotation * Vector3.forward);

        if (up < 0.5f || up > 3.5f)
        {
            Debug.LogWarning($"[LedgeController] Medida de manos sospechosa (altura {up:F2} m sobre los pies). " +
                             "Se usan los valores manuales.", this);
            yield break;
        }

        targetHandsToRoot = up + wristBelowEdge;
        targetDistance = forward + handsWallGap;

        if (logCalibration)
        {
            Debug.Log($"[LedgeController] Calibración: manos a {up:F2} m sobre los pies y {forward:F2} m por delante. " +
                      $"=> Hands To Root = {targetHandsToRoot:F2}, Distance From Wall = {targetDistance:F2}", this);
        }
    }



    private void UpdateShimmy(float dt)
    {
        if (autoCalibrateFromHands)
        {
            float step = calibrationSpeed * dt;
            currentHandsToRoot = Mathf.MoveTowards(currentHandsToRoot, targetHandsToRoot, step);
            currentDistance = Mathf.MoveTowards(currentDistance, targetDistance, step);
        }
        else
        {
            currentHandsToRoot = handsToRoot;
            currentDistance = distanceFromWall;
        }

        float x = input.Move.x;
        if (Mathf.Abs(x) < inputDeadZone) x = 0f;
        if (shimmyPreview) x = 0f;   

        Vector3 playerRight = ledge.HangRotation * Vector3.right;
        float axisSign = Vector3.Dot(playerRight, ledge.Axis) >= 0f ? 1f : -1f;

        float speed = Mathf.Max(0.01f, shimmySpeed);
        float newT = ledge.ClampT(t + axisSign * x * speed * dt);   
        float movedRight = (newT - t) * axisSign;                   
        t = newT;

        transform.SetPositionAndRotation(
            HangBasePosition() + CurrentShimmyOffset(),
            ledge.HangRotation);

        float animX = dt > 0f ? Mathf.Clamp(movedRight / (speed * dt), -1f, 1f) : 0f;
        if (shimmyPreview) animX = shimmyPreviewValue;
        bridge.SetShimmy(animX);
    }


    private Vector3 CurrentShimmyOffset()
    {
        float sx = bridge.CurrentShimmy;
        Vector2 o = shimmyLeftOffset * Mathf.Clamp01(-sx) + shimmyRightOffset * Mathf.Clamp01(sx);
        return ledge.Normal * o.x + Vector3.up * o.y;
    }



    private IEnumerator ClimbRoutine()
    {
        phase = Phase.Climbing;
        state.SetState(PlayerState.Climbing);

        bridge.SetHanging(false);
        bridge.SetShimmy(0f);


        if (!bridge.CrossFadeToState(climbStateName, 0.1f))
            bridge.TriggerClimb();

        Animator anim = bridge.Animator;
        int climbHash = Animator.StringToHash(climbStateName);
        bool canScrub = anim != null && anim.HasState(0, climbHash);

        if (climbPreview && !canScrub)
        {
            Debug.LogWarning($"[LedgeController] Modo de ajuste de subida: no existe el estado '{climbStateName}'.", this);
        }

        Vector3 start = HangBasePosition();            // idle, sin ajuste de shimmy
        Vector3 target = ledge.GetClimbTarget(t);
        float duration = Mathf.Max(0.05f, climbDuration);

        float elapsed = 0f;
        bool scrubbing = false;

        while (elapsed < duration || (climbPreview && canScrub))
        {
            bool previewing = climbPreview && canScrub;

            if (previewing)
            {
                scrubbing = true;
                anim.speed = 0f;
                elapsed = climbPreviewProgress * duration;
                anim.Play(climbHash, 0, climbPreviewProgress);
            }
            else
            {
                if (scrubbing)
                {
                    scrubbing = false;
                    anim.speed = 1f;
                }
                elapsed += Time.deltaTime;
            }

            float n = Mathf.Clamp01(elapsed / duration);

            float v = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(n / verticalEnd));
            float h = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((n - horizontalStart) / (1f - horizontalStart)));

            Vector3 pos = new Vector3(
                Mathf.Lerp(start.x, target.x, h),
                Mathf.Lerp(start.y, target.y, v),
                Mathf.Lerp(start.z, target.z, h));

            transform.position = pos + EvaluateClimbOffset(n, elapsed, duration, !previewing);

            yield return null;
        }

        if (anim != null) anim.speed = 1f;
        // Devolver el control en la plataforma.
        ReleaseToControl(target, ledge.HangRotation, PlayerState.Grounded);
        detector.BlockFor(0.5f);
        OnClimbFinished?.Invoke();
    }

    private Vector3 EvaluateClimbOffset(float n, float elapsed, float duration, bool applyBlend)
    {
        float mid = climbMiddleAt;

        Vector2 o = n < mid
            ? Vector2.Lerp(climbOffsetStart, climbOffsetMiddle, Mathf.SmoothStep(0f, 1f, n / mid))
            : Vector2.Lerp(climbOffsetMiddle, climbOffsetEnd, Mathf.SmoothStep(0f, 1f, (n - mid) / (1f - mid)));

        if (applyBlend && climbOffsetBlend > 0f)
        {
            float blendIn = Mathf.SmoothStep(0f, 1f, elapsed / climbOffsetBlend);
            float blendOut = Mathf.SmoothStep(0f, 1f, (duration - elapsed) / climbOffsetBlend);
            o *= Mathf.Min(blendIn, blendOut);
        }

        return ledge.Normal * o.x + Vector3.up * o.y;
    }

   
    private void Drop()
    {
        bridge.SetHanging(false);
        bridge.SetShimmy(0f);

        Vector3 pos = transform.position + ledge.Normal * dropPushAway;
        ReleaseToControl(pos, transform.rotation, PlayerState.Airborne);

        detector.BlockFor(regrabCooldown);
        OnReleased?.Invoke();
    }


    public void CancelAndRelease()
    {
        StopAllCoroutines();

        if (bridge.Animator != null) bridge.Animator.speed = 1f;
        if (phase == Phase.None) return;

        bridge.SetHanging(false);
        bridge.SetShimmy(0f);
        ReleaseToControl(transform.position, transform.rotation, PlayerState.Airborne);
        detector.BlockFor(regrabCooldown);
    }

    private void ReleaseToControl(Vector3 position, Quaternion rotation, PlayerState nextState)
    {
        controller.TeleportTo(position, rotation);
        controller.SetControllerEnabled(true);   

        state.SetState(nextState);
        phase = Phase.None;
        ledge = null;
    }

    
    private void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying || ledge == null || bridge == null || bridge.Animator == null) return;

        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(ledge.GetPoint(t), 0.08f);

        Gizmos.color = Color.green;
        Transform l = bridge.Animator.GetBoneTransform(HumanBodyBones.LeftHand);
        Transform r = bridge.Animator.GetBoneTransform(HumanBodyBones.RightHand);
        if (l != null) Gizmos.DrawWireSphere(l.position, 0.06f);
        if (r != null) Gizmos.DrawWireSphere(r.position, 0.06f);
    }
}
