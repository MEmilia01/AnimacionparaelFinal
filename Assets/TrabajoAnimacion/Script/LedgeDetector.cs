using System;
using UnityEngine;

/// <summary>
/// Detecta si el personaje, estando en el aire, tiene una cornisa al alcance de las manos.
/// NO agarra nada: solo avisa (HasCandidate / Candidate / OnLedgeDetected).
/// El agarre lo hará el LedgeController (siguiente script).
///
/// Una cornisa es "alcanzable" si se cumple todo esto:
///   - El personaje está en estado Airborne y no está bloqueado (cooldown).
///   - No está subiendo rápido (ya está cerca del punto más alto o cayendo).
///   - Mira hacia la pared.
///   - Sus manos están dentro del tramo, a poca distancia de la pared
///     y a una altura cercana al borde.
/// </summary>
[RequireComponent(typeof(PlayerController))]
[RequireComponent(typeof(PlayerStateMachine))]
public class LedgeDetector : MonoBehaviour
{
    [Header("Alcance de las manos")]
    [Tooltip("Altura de las manos con los brazos arriba, medida desde los pies (m).")]
    [SerializeField] private float reachHeight = 1.9f;
    [Tooltip("Distancia máxima entre las manos y la pared (m).")]
    [SerializeField] private float maxDistanceFromWall = 0.8f;
    [Tooltip("Diferencia máxima de altura entre las manos y el borde (m).")]
    [SerializeField] private float verticalTolerance = 0.4f;
    [Tooltip("Cuánto puede quedarse fuera de los extremos del tramo y aun así agarrar (m).")]
    [SerializeField] private float endTolerance = 0.2f;

    [Header("Condiciones del personaje")]
    [Tooltip("1 = mirando justo a la pared. 0.3 admite ángulos de hasta ~70°.")]
    [SerializeField, Range(-1f, 1f)] private float minFacingDot = 0.3f;
    [Tooltip("Si sube más rápido que esto (m/s) todavía no puede agarrar.")]
    [SerializeField] private float maxRisingSpeed = 3f;

    [Header("Depuración")]
    [SerializeField] private bool logDetection = true;

    /// <summary>True si este frame hay una cornisa agarrable.</summary>
    public bool HasCandidate { get; private set; }
    public LedgeHit Candidate { get; private set; }

    /// <summary>Se lanza cada frame mientras haya una cornisa agarrable.</summary>
    public event Action<LedgeHit> OnLedgeDetected;

    private PlayerController controller;
    private PlayerStateMachine state;
    private float blockedUntil;

    public bool IsBlocked => Time.time < blockedUntil;

    /// <summary>
    /// Impide detectar durante unos segundos. Llamar al soltarse de una cornisa
    /// para no volver a agarrarse al instante.
    /// </summary>
    public void BlockFor(float seconds)
    {
        blockedUntil = Mathf.Max(blockedUntil, Time.time + seconds);
    }

    private void Awake()
    {
        controller = GetComponent<PlayerController>();
        state = GetComponent<PlayerStateMachine>();
    }

    // LateUpdate: el PlayerController ya movió al personaje en Update.
    private void LateUpdate()
    {
        bool hadCandidate = HasCandidate;
        HasCandidate = false;

        if (!state.CanGrabLedge || IsBlocked) return;
        if (controller.VerticalVelocity > maxRisingSpeed) return;

        if (!TryFindBestLedge(out LedgeHit hit)) return;

        Candidate = hit;
        HasCandidate = true;

        if (logDetection && !hadCandidate)
        {
            Debug.Log($"[LedgeDetector] Cornisa detectada: {hit.Ledge.name} " +
                      $"(a {hit.DistanceAlong:F2} m del extremo A)", hit.Ledge);
        }

        OnLedgeDetected?.Invoke(hit);
    }

    private bool TryFindBestLedge(out LedgeHit best)
    {
        best = default;
        bool found = false;
        float bestScore = float.MaxValue;

        Vector3 hands = transform.position + Vector3.up * reachHeight;
        var ledges = Ledge.All;

        for (int i = 0; i < ledges.Count; i++)
        {
            Ledge ledge = ledges[i];
            if (ledge == null || !ledge.GrabEnabled) continue;

            // 1) Mirando hacia la pared (su forward es opuesto a la normal de la cornisa).
            if (Vector3.Dot(transform.forward, -ledge.Normal) < minFacingDot) continue;

            // 2) Manos dentro del tramo (con una pequeña tolerancia en los extremos).
            float rawT = ledge.ProjectT(hands);
            if (rawT < -endTolerance || rawT > ledge.Length + endTolerance) continue;

            float t = ledge.ClampT(rawT);
            Vector3 grabPoint = ledge.GetPoint(t);
            Vector3 toHands = hands - grabPoint;

            // 3) Delante de la pared y a poca distancia.
            float outward = Vector3.Dot(toHands, ledge.Normal);
            if (outward < -0.1f || outward > maxDistanceFromWall) continue;

            // 4) A una altura cercana al borde.
            float vertical = toHands.y;
            if (Mathf.Abs(vertical) > verticalTolerance) continue;

            // Nos quedamos con la cornisa más cercana.
            float score = outward + Mathf.Abs(vertical);
            if (score < bestScore)
            {
                bestScore = score;
                found = true;
                best = new LedgeHit { Ledge = ledge, DistanceAlong = t, GrabPoint = grabPoint };
            }
        }

        return found;
    }

    // ---------- Gizmos: selecciona Player para verlos ----------

    private void OnDrawGizmosSelected()
    {
        Vector3 hands = transform.position + Vector3.up * reachHeight;

        // Punto de las manos y radio de alcance
        Gizmos.color = new Color(0f, 1f, 1f, 0.9f);
        Gizmos.DrawWireSphere(hands, 0.1f);
        Gizmos.color = new Color(1f, 1f, 0f, 0.4f);
        Gizmos.DrawWireSphere(hands, maxDistanceFromWall);

        // Línea verde hacia el punto de agarre detectado
        if (Application.isPlaying && HasCandidate)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawLine(hands, Candidate.GrabPoint);
            Gizmos.DrawWireSphere(Candidate.GrabPoint, 0.15f);
        }
    }
}