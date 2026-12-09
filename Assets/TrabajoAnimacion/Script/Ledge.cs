using System.Collections.Generic;
using UnityEngine;

/// <summary>Resultado de una detección: qué cornisa y en qué punto agarrarse.</summary>
public struct LedgeHit
{
    public Ledge Ledge;
    /// <summary>Distancia (m) desde el extremo A hasta el punto de agarre, ya limitada por los márgenes.</summary>
    public float DistanceAlong;
    /// <summary>Punto de la cornisa donde van las manos.</summary>
    public Vector3 GrabPoint;
}

/// <summary>
/// Describe una cornisa recta. Se coloca en un GameObject vacío situado en el
/// CENTRO del borde superior de la plataforma (donde irían las manos).
///
/// Convención del objeto (¡importante!):
///   - Eje Z azul (forward)  -> apunta hacia FUERA de la pared, hacia donde cuelga el personaje.
///   - Eje X rojo  (right)   -> es la dirección en la que se extiende la cornisa.
///   - Solo se rota en Y. No se escala (la longitud se define en este script).
/// </summary>
public class Ledge : MonoBehaviour
{
    // Registro de todas las cornisas de la escena (así el detector no necesita colliders).
    private static readonly List<Ledge> all = new List<Ledge>();
    public static IReadOnlyList<Ledge> All => all;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => all.Clear();

    [Header("Tramo recto")]
    [Tooltip("Longitud total del tramo en metros. Se extiende a ambos lados del centro.")]
    [SerializeField, Min(0.1f)] private float length = 5f;
    [Tooltip("Distancia mínima que el personaje debe mantener respecto a cada extremo.")]
    [SerializeField, Min(0f)] private float endMargin = 0.4f;

    [Header("Subida")]
    [Tooltip("Cuánto se adentra el personaje en la plataforma al subir (m).")]
    [SerializeField] private float climbForwardOffset = 0.5f;
    [Tooltip("Pequeña altura extra sobre el borde para no atravesar el suelo (m).")]
    [SerializeField] private float climbUpOffset = 0.05f;

    [Header("Estado")]
    [SerializeField] private bool grabEnabled = true;

    // ---------- Geometría ----------

    public bool GrabEnabled { get => grabEnabled; set => grabEnabled = value; }
    public float Length => length;

    /// <summary>Dirección de la cornisa (de A a B), siempre horizontal.</summary>
    public Vector3 Axis => Flat(transform.right);

    /// <summary>Normal horizontal que sale de la pared hacia el vacío.</summary>
    public Vector3 Normal => Flat(transform.forward);

    public Vector3 PointA => transform.position - Axis * (length * 0.5f);
    public Vector3 PointB => transform.position + Axis * (length * 0.5f);

    /// <summary>Orientación que debe tener el personaje colgado (mirando a la pared).</summary>
    public Quaternion HangRotation => Quaternion.LookRotation(-Normal, Vector3.up);

    /// <summary>Punto de la cornisa a t metros desde A.</summary>
    public Vector3 GetPoint(float t) => PointA + Axis * t;

    /// <summary>Distancia (sin limitar) de la proyección de un punto sobre la cornisa, medida desde A.</summary>
    public float ProjectT(Vector3 worldPoint) => Vector3.Dot(worldPoint - PointA, Axis);

    /// <summary>Limita t a la zona permitida, respetando los márgenes de los extremos.</summary>
    public float ClampT(float t)
    {
        float min = endMargin;
        float max = length - endMargin;
        if (min > max) return length * 0.5f;
        return Mathf.Clamp(t, min, max);
    }

    /// <summary>
    /// Posición de la raíz del personaje colgado en el punto t.
    /// handsToRoot = distancia vertical desde las manos hasta los pies (raíz).
    /// distanceFromWall = separación horizontal respecto a la pared.
    /// </summary>
    public Vector3 GetHangPosition(float t, float handsToRoot, float distanceFromWall)
    {
        return GetPoint(t) + Normal * distanceFromWall - Vector3.up * handsToRoot;
    }

    /// <summary>Posición donde queda el personaje al terminar de subir.</summary>
    public Vector3 GetClimbTarget(float t)
    {
        return GetPoint(t) - Normal * climbForwardOffset + Vector3.up * climbUpOffset;
    }

    private static Vector3 Flat(Vector3 v)
    {
        v = Vector3.ProjectOnPlane(v, Vector3.up);
        return v.sqrMagnitude < 1e-6f ? Vector3.forward : v.normalized;
    }

    // ---------- Registro ----------

    private void OnEnable()
    {
        if (!all.Contains(this)) all.Add(this);
    }

    private void OnDisable()
    {
        all.Remove(this);
    }

    // ---------- Gizmos (solo en la Scene View) ----------

    private void OnDrawGizmos()
    {
        Vector3 a = PointA;
        Vector3 b = PointB;

        // Tramo completo (amarillo) y extremos
        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(a, b);
        Gizmos.DrawWireSphere(a, 0.12f);
        Gizmos.DrawWireSphere(b, 0.12f);

        // Zona realmente utilizable por el personaje (verde)
        Gizmos.color = Color.green;
        Vector3 lift = Vector3.up * 0.03f;
        Gizmos.DrawLine(GetPoint(ClampT(0f)) + lift, GetPoint(ClampT(length)) + lift);

        // Normal: hacia donde cuelga el personaje (cian)
        Vector3 n = Normal;
        Vector3 tip = transform.position + n * 0.9f;
        Vector3 side = Vector3.Cross(Vector3.up, n) * 0.12f;
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(transform.position, tip);
        Gizmos.DrawLine(tip, tip - n * 0.2f + side);
        Gizmos.DrawLine(tip, tip - n * 0.2f - side);

        // Punto de destino de la subida (magenta)
        Gizmos.color = Color.magenta;
        Gizmos.DrawWireSphere(GetClimbTarget(length * 0.5f), 0.1f);
    }
}