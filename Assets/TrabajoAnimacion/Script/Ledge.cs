using System.Collections.Generic;
using UnityEngine;

public struct LedgeHit
{
    public Ledge Ledge;
    public float DistanceAlong;
    public Vector3 GrabPoint;
}


public class Ledge : MonoBehaviour
{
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


    public bool GrabEnabled { get => grabEnabled; set => grabEnabled = value; }
    public float Length => length;

    public Vector3 Axis => Flat(transform.right);

    public Vector3 Normal => Flat(transform.forward);

    public Vector3 PointA => transform.position - Axis * (length * 0.5f);
    public Vector3 PointB => transform.position + Axis * (length * 0.5f);

    public Quaternion HangRotation => Quaternion.LookRotation(-Normal, Vector3.up);

    public Vector3 GetPoint(float t) => PointA + Axis * t;

    public float ProjectT(Vector3 worldPoint) => Vector3.Dot(worldPoint - PointA, Axis);

    public float ClampT(float t)
    {
        float min = endMargin;
        float max = length - endMargin;
        if (min > max) return length * 0.5f;
        return Mathf.Clamp(t, min, max);
    }


    public Vector3 GetHangPosition(float t, float handsToRoot, float distanceFromWall)
    {
        return GetPoint(t) + Normal * distanceFromWall - Vector3.up * handsToRoot;
    }

    public Vector3 GetClimbTarget(float t)
    {
        return GetPoint(t) - Normal * climbForwardOffset + Vector3.up * climbUpOffset;
    }

    private static Vector3 Flat(Vector3 v)
    {
        v = Vector3.ProjectOnPlane(v, Vector3.up);
        return v.sqrMagnitude < 1e-6f ? Vector3.forward : v.normalized;
    }


    private void OnEnable()
    {
        if (!all.Contains(this)) all.Add(this);
    }

    private void OnDisable()
    {
        all.Remove(this);
    }


    private void OnDrawGizmos()
    {
        Vector3 a = PointA;
        Vector3 b = PointB;

        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(a, b);
        Gizmos.DrawWireSphere(a, 0.12f);
        Gizmos.DrawWireSphere(b, 0.12f);

        Gizmos.color = Color.green;
        Vector3 lift = Vector3.up * 0.03f;
        Gizmos.DrawLine(GetPoint(ClampT(0f)) + lift, GetPoint(ClampT(length)) + lift);

        Vector3 n = Normal;
        Vector3 tip = transform.position + n * 0.9f;
        Vector3 side = Vector3.Cross(Vector3.up, n) * 0.12f;
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(transform.position, tip);
        Gizmos.DrawLine(tip, tip - n * 0.2f + side);
        Gizmos.DrawLine(tip, tip - n * 0.2f - side);

        Gizmos.color = Color.magenta;
        Gizmos.DrawWireSphere(GetClimbTarget(length * 0.5f), 0.1f);
    }
}