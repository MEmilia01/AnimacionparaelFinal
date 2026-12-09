using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// Gestiona todo lo que ocurre en una cornisa:
///   1. Agarre: al recibir una cornisa del LedgeDetector, apaga el CharacterController,
///      coloca al personaje frente al borde (posición + orientación suavizadas) y
///      lo deja colgado.
///   2. Shimmy: A/D mueven al personaje a lo largo del tramo, respetando los extremos.
///   3. Subida: con la tecla de subir reproduce el clip y lleva al personaje arriba.
///   4. Soltarse: con la tecla de soltar vuelve al aire y a la animación de caída.
///
/// Mientras cuelga, el estado es Hanging: el PlayerController no aplica gravedad
/// y el contador de caída del ragdoll no debe avanzar (solo cuenta en Airborne).
/// </summary>
[RequireComponent(typeof(PlayerController))]
[RequireComponent(typeof(PlayerStateMachine))]
[RequireComponent(typeof(PlayerInputReader))]
[RequireComponent(typeof(PlayerAnimatorBridge))]
[RequireComponent(typeof(LedgeDetector))]
public class LedgeController : MonoBehaviour
{
    private enum Phase { None, Snapping, Hanging, Climbing }

    [Header("Posición colgado")]
    [Tooltip("Distancia vertical de las manos a los pies (raíz) con el personaje colgado (m). Ajustar viendo la animación.")]
    [SerializeField] private float handsToRoot = 2.0f;
    [Tooltip("Separación horizontal entre la raíz del personaje y la pared (m).")]
    [SerializeField] private float distanceFromWall = 0.35f;
    [Tooltip("Tiempo que tarda en colocarse al agarrarse (s).")]
    [SerializeField] private float snapDuration = 0.2f;

    [Header("Shimmy")]
    [Tooltip("Velocidad lateral por la cornisa (m/s). Ajustar para que las manos no patinen.")]
    [SerializeField] private float shimmySpeed = 0.8f;
    [SerializeField, Range(0f, 0.5f)] private float inputDeadZone = 0.15f;

    [Header("Subida")]
    [Tooltip("Duración del movimiento de subida (s). Igualar a la duración del clip 'Braced Hang To Crouch'.")]
    [SerializeField] private float climbDuration = 2.0f;
    [Tooltip("Fracción de la subida (0-1) a la que termina el movimiento vertical.")]
    [SerializeField, Range(0.1f, 1f)] private float verticalEnd = 0.7f;
    [Tooltip("Fracción de la subida (0-1) a la que empieza el movimiento hacia dentro de la plataforma.")]
    [SerializeField, Range(0f, 0.9f)] private float horizontalStart = 0.65f;

    [Header("Soltarse")]
    [Tooltip("Cuánto se separa de la pared al soltarse (m).")]
    [SerializeField] private float dropPushAway = 0.15f;
    [Tooltip("Tiempo sin poder volver a agarrarse tras soltarse (s).")]
    [SerializeField] private float regrabCooldown = 0.6f;

    // ---------- Estado público ----------

    public bool IsHanging => state.Current == PlayerState.Hanging;
    public Ledge CurrentLedge => ledge;

    /// <summary>Distancia (m) desde el extremo A de la cornisa actual.</summary>
    public float PositionAlong => t;

    public event Action OnGrabbed;
    public event Action OnReleased;
    public event Action OnClimbFinished;

    // ---------- Privado ----------

    private PlayerController controller;
    private PlayerStateMachine state;
    private PlayerInputReader input;
    private PlayerAnimatorBridge bridge;
    private LedgeDetector detector;

    private Phase phase = Phase.None;
    private Ledge ledge;
    private float t;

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

    // =====================================================================
    //  1. AGARRE
    // =====================================================================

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

        // El control pasa a este script: estado Hanging y sin CharacterController.
        state.SetState(PlayerState.Hanging);
        controller.SetControllerEnabled(false);

        bridge.SetHanging(true);
        bridge.SetShimmy(0f);

        Vector3 startPos = transform.position;
        Quaternion startRot = transform.rotation;
        Vector3 endPos = ledge.GetHangPosition(t, handsToRoot, distanceFromWall);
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
    }

    // =====================================================================
    //  2. SHIMMY
    // =====================================================================

    private void UpdateShimmy(float dt)
    {
        float x = input.Move.x;
        if (Mathf.Abs(x) < inputDeadZone) x = 0f;

        // La derecha del personaje (mirando a la pared) respecto al eje A->B de la cornisa.
        Vector3 playerRight = ledge.HangRotation * Vector3.right;
        float axisSign = Vector3.Dot(playerRight, ledge.Axis) >= 0f ? 1f : -1f;

        float speed = Mathf.Max(0.01f, shimmySpeed);
        float newT = ledge.ClampT(t + axisSign * x * speed * dt);   // respeta los extremos
        float movedRight = (newT - t) * axisSign;                   // m hacia la derecha del personaje
        t = newT;

        transform.SetPositionAndRotation(
            ledge.GetHangPosition(t, handsToRoot, distanceFromWall),
            ledge.HangRotation);

        // Lo que se envía al Animator es el movimiento REAL: en un extremo vale 0 y vuelve al reposo.
        float animX = dt > 0f ? Mathf.Clamp(movedRight / (speed * dt), -1f, 1f) : 0f;
        bridge.SetShimmy(animX);
    }

    // =====================================================================
    //  3. SUBIDA
    // =====================================================================

    private IEnumerator ClimbRoutine()
    {
        phase = Phase.Climbing;
        state.SetState(PlayerState.Climbing);

        // IMPORTANTE: IsHanging se apaga en el mismo frame que se lanza Climb.
        // En el Animator, Hang -> Climb debe ir ANTES que Hang -> Falling.
        bridge.SetHanging(false);
        bridge.SetShimmy(0f);
        bridge.TriggerClimb();

        Vector3 start = transform.position;
        Vector3 target = ledge.GetClimbTarget(t);
        float duration = Mathf.Max(0.05f, climbDuration);

        // Primero sube pegado a la pared; después avanza sobre la plataforma.
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float n = Mathf.Clamp01(elapsed / duration);

            float v = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(n / verticalEnd));
            float h = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((n - horizontalStart) / (1f - horizontalStart)));

            transform.position = new Vector3(
                Mathf.Lerp(start.x, target.x, h),
                Mathf.Lerp(start.y, target.y, v),
                Mathf.Lerp(start.z, target.z, h));

            yield return null;
        }

        // Devolver el control en la plataforma.
        ReleaseToControl(target, ledge.HangRotation, PlayerState.Grounded);
        detector.BlockFor(0.5f);
        OnClimbFinished?.Invoke();
    }

    // =====================================================================
    //  4. SOLTARSE
    // =====================================================================

    private void Drop()
    {
        bridge.SetHanging(false);
        bridge.SetShimmy(0f);

        Vector3 pos = transform.position + ledge.Normal * dropPushAway;
        ReleaseToControl(pos, transform.rotation, PlayerState.Airborne);

        detector.BlockFor(regrabCooldown);
        OnReleased?.Invoke();
    }

    /// <summary>
    /// Cancela la cornisa desde fuera (reinicio de la demo, ragdoll...).
    /// </summary>
    public void CancelAndRelease()
    {
        StopAllCoroutines();
        if (phase == Phase.None) return;

        bridge.SetHanging(false);
        bridge.SetShimmy(0f);
        ReleaseToControl(transform.position, transform.rotation, PlayerState.Airborne);
        detector.BlockFor(regrabCooldown);
    }

    private void ReleaseToControl(Vector3 position, Quaternion rotation, PlayerState nextState)
    {
        // El CharacterController sigue apagado aquí: TeleportTo coloca sin que choque.
        controller.TeleportTo(position, rotation);
        controller.SetControllerEnabled(true);   // limpia velocidades y entradas pendientes

        state.SetState(nextState);
        phase = Phase.None;
        ledge = null;
    }
}