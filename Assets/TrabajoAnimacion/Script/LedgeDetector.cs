using System;
using UnityEngine;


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
    [Tooltip("Mientras estás en el aire, escribe en la consola (cada 0.5 s) por qué NO se agarra a la cornisa más cercana.")]
    [SerializeField] private bool logRejections = false;

    public bool HasCandidate { get; private set; }
    public LedgeHit Candidate { get; private set; }

    public event Action<LedgeHit> OnLedgeDetected;

    private PlayerController controller;
    private PlayerStateMachine state;
    private float blockedUntil;

    // Diagnóstico
    private string lastReason;
    private float closestRejectDistance;
    private float nextRejectionLog;

    public bool IsBlocked => Time.time < blockedUntil;

  
    public void BlockFor(float seconds)
    {
        blockedUntil = Mathf.Max(blockedUntil, Time.time + seconds);
    }

    private void Awake()
    {
        controller = GetComponent<PlayerController>();
        state = GetComponent<PlayerStateMachine>();
    }

    private void LateUpdate()
    {
        bool hadCandidate = HasCandidate;
        HasCandidate = false;

        if (!state.CanGrabLedge) return;

        if (IsBlocked)
        {
            LogReason("Bloqueado por el cooldown tras soltarte o subir.");
            return;
        }

        if (controller.VerticalVelocity > maxRisingSpeed)
        {
            LogReason($"Subes demasiado rápido ({controller.VerticalVelocity:F1} m/s, máximo {maxRisingSpeed:F1}). " +
                      "Espera a estar cerca del punto más alto del salto.");
            return;
        }

        if (!TryFindBestLedge(out LedgeHit hit))
        {
            LogReason(lastReason);
            return;
        }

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

        lastReason = "No hay ningún Ledge activo en la escena (comprueba que el objeto y el componente Ledge están activados).";
        closestRejectDistance = float.MaxValue;

        Vector3 hands = transform.position + Vector3.up * reachHeight;
        var ledges = Ledge.All;

        for (int i = 0; i < ledges.Count; i++)
        {
            Ledge ledge = ledges[i];
            if (ledge == null) continue;

            float rawT = ledge.ProjectT(hands);
            float distToLedge = Vector3.Distance(hands, ledge.GetPoint(Mathf.Clamp(rawT, 0f, ledge.Length)));

            if (!ledge.GrabEnabled)
            {
                Reject($"'{ledge.name}' tiene Grab Enabled desactivado.", distToLedge);
                continue;
            }

            float facing = Vector3.Dot(transform.forward, -ledge.Normal);
            if (facing < minFacingDot)
            {
                Reject($"'{ledge.name}': no miras hacia la pared (dot = {facing:F2}, mínimo {minFacingDot:F2}). " +
                       "Si ya miras hacia la pared, la flecha cian del Ledge apunta hacia DENTRO de ella: gira el Ledge 180° en Y.",
                       distToLedge);
                continue;
            }

            if (rawT < -endTolerance || rawT > ledge.Length + endTolerance)
            {
                Reject($"'{ledge.name}': estás fuera del tramo (posición {rawT:F2} m, el tramo va de 0 a {ledge.Length:F1} m).",
                       distToLedge);
                continue;
            }

            float t = ledge.ClampT(rawT);
            Vector3 grabPoint = ledge.GetPoint(t);
            Vector3 toHands = hands - grabPoint;

            float outward = Vector3.Dot(toHands, ledge.Normal);
            if (outward < -0.1f || outward > maxDistanceFromWall)
            {
                string hint = outward < -0.1f
                    ? "Es negativa: la línea del Ledge queda DETRÁS de tus manos (está dentro de la pared o la flecha cian apunta al revés)."
                    : "Es demasiado grande: acércate más a la pared o acerca el Ledge a su superficie.";
                Reject($"'{ledge.name}': distancia a la pared = {outward:F2} m (debe estar entre -0.10 y {maxDistanceFromWall:F2}). {hint}",
                       distToLedge);
                continue;
            }

            float vertical = toHands.y;
            if (Mathf.Abs(vertical) > verticalTolerance)
            {
                string where = vertical > 0f ? "por ENCIMA" : "por DEBAJO";
                Reject($"'{ledge.name}': tus manos están {where} del borde por {Mathf.Abs(vertical):F2} m " +
                       $"(tolerancia {verticalTolerance:F2}). Ajusta la altura del Ledge o Reach Height.",
                       distToLedge);
                continue;
            }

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

    private void Reject(string reason, float distance)
    {
        if (distance >= closestRejectDistance) return;
        closestRejectDistance = distance;
        lastReason = reason;
    }

    private void LogReason(string reason)
    {
        if (!logRejections || Time.time < nextRejectionLog) return;
        nextRejectionLog = Time.time + 0.5f;
        Debug.Log("[LedgeDetector] No se agarra: " + reason, this);
    }


    private void OnDrawGizmosSelected()
    {
        Vector3 hands = transform.position + Vector3.up * reachHeight;

        Gizmos.color = new Color(0f, 1f, 1f, 0.9f);
        Gizmos.DrawWireSphere(hands, 0.1f);
        Gizmos.color = new Color(1f, 1f, 0f, 0.4f);
        Gizmos.DrawWireSphere(hands, maxDistanceFromWall);

        if (Application.isPlaying && HasCandidate)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawLine(hands, Candidate.GrabPoint);
            Gizmos.DrawWireSphere(Candidate.GrabPoint, 0.15f);
        }
    }
}