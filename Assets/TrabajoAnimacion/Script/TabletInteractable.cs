using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// La tablet que hay sobre la mesa. Se coloca en el propio objeto de la tablet (un cubo plano).
///
/// Se encarga de:
///   - Tener dos configuraciones de altura (baja y alta) para probar la recogida.
///   - Dar sus puntos de agarre (extremos izquierdo y derecho) calculados a partir
///     del tamaño real del collider, así siguen siendo correctos si cambia su escala.
///   - Acoplarse a un hueso (espalda o mano) y volver a la mesa.
///
/// No sabe nada del personaje: el TabletPickupController es quien la usa.
/// </summary>
[RequireComponent(typeof(BoxCollider))]
public class TabletInteractable : MonoBehaviour
{
    // Registro de tablets de la escena (sin colliders ni físicas para detectarlas).
    private static readonly List<TabletInteractable> all = new List<TabletInteractable>();
    public static IReadOnlyList<TabletInteractable> All => all;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => all.Clear();

    [Header("Configuraciones de altura (objetos vacíos en la escena)")]
    [SerializeField] private Transform lowSlot;
    [SerializeField] private Transform highSlot;
    [SerializeField] private bool startHigh = false;
    [Tooltip("Tecla de depuración para alternar entre altura baja y alta (solo si no está recogida).")]
    [SerializeField] private KeyCode toggleHeightKey = KeyCode.H;

    [Header("Interacción")]
    [Tooltip("Distancia horizontal máxima del jugador a la tablet para poder recogerla (m).")]
    [SerializeField] private float interactRadius = 1.4f;
    [Tooltip("Altura máxima de la tablet respecto a los pies del jugador para poder alcanzarla (m).")]
    [SerializeField] private float maxReachHeight = 2.0f;

    // ---------- Estado público ----------

    public bool IsPickedUp { get; private set; }
    public bool IsHigh { get; private set; }
    public float InteractRadius => interactRadius;
    public float MaxReachHeight => maxReachHeight;

    /// <summary>Centro de la tablet en el mundo.</summary>
    public Vector3 Center => transform.TransformPoint(Box.center);

    /// <summary>Tamaño real (en el mundo) de la tablet.</summary>
    public Vector3 WorldSize
    {
        get
        {
            Vector3 s = transform.lossyScale;
            return new Vector3(
                Mathf.Abs(Box.size.x * s.x),
                Mathf.Abs(Box.size.y * s.y),
                Mathf.Abs(Box.size.z * s.z));
        }
    }

    /// <summary>Punto de agarre del borde izquierdo (eje X local negativo).</summary>
    public Vector3 LeftGripPoint => GripPoint(-1f);

    /// <summary>Punto de agarre del borde derecho (eje X local positivo).</summary>
    public Vector3 RightGripPoint => GripPoint(1f);

    // ---------- Privado ----------

    private BoxCollider box;
    private BoxCollider Box => box != null ? box : (box = GetComponent<BoxCollider>());

    private Transform originalParent;
    private Vector3 originalLocalScale;
    private Vector3 worldScaleWhileFree;

    private void Awake()
    {
        // La tablet no debe bloquear al CharacterController.
        Box.isTrigger = true;

        originalParent = transform.parent;
        originalLocalScale = transform.localScale;
        worldScaleWhileFree = transform.lossyScale;

        IsHigh = startHigh;
        ApplySlot();
    }

    private void OnEnable()
    {
        if (!all.Contains(this)) all.Add(this);
    }

    private void OnDisable()
    {
        all.Remove(this);
    }

    private void Update()
    {
        if (!IsPickedUp && Input.GetKeyDown(toggleHeightKey))
            ToggleHeight();
    }

    // =====================================================================
    //  Alturas
    // =====================================================================

    public void SetHigh(bool high)
    {
        IsHigh = high;
        if (!IsPickedUp) ApplySlot();
    }

    public void ToggleHeight() => SetHigh(!IsHigh);

    private void ApplySlot()
    {
        Transform slot = IsHigh ? highSlot : lowSlot;
        if (slot == null) return;
        transform.SetPositionAndRotation(slot.position, slot.rotation);
    }

    // =====================================================================
    //  Acoplar a un hueso / volver a la mesa 
    // =====================================================================

    /// <summary>
    /// Pone la tablet como hija de un socket (espalda o mano) conservando su tamaño real.
    /// </summary>
    public void AttachTo(Transform socket, Vector3 localPosition, Vector3 localEuler)
    {
        if (!IsPickedUp)
            worldScaleWhileFree = transform.lossyScale;

        IsPickedUp = true;
        Box.enabled = false;

        transform.SetParent(socket, false);

        // Compensar la escala del padre para que la tablet no cambie de tamaño.
        Vector3 p = socket.lossyScale;
        transform.localScale = new Vector3(
            SafeDivide(worldScaleWhileFree.x, p.x),
            SafeDivide(worldScaleWhileFree.y, p.y),
            SafeDivide(worldScaleWhileFree.z, p.z));

        transform.localPosition = localPosition;
        transform.localRotation = Quaternion.Euler(localEuler);
    }

    /// <summary>Devuelve la tablet a la mesa (en la altura actual). Útil para reiniciar la demo.</summary>
    public void ResetTablet()
    {
        transform.SetParent(originalParent, true);
        transform.localScale = originalLocalScale;

        IsPickedUp = false;
        Box.enabled = true;
        ApplySlot();
    }

    // =====================================================================
    //  Utilidades
    // =====================================================================

    private Vector3 GripPoint(float side)
    {
        Vector3 local = Box.center + new Vector3(side * Box.size.x * 0.5f, 0f, 0f);
        return transform.TransformPoint(local);
    }

    private static float SafeDivide(float a, float b)
    {
        return Mathf.Abs(b) < 1e-5f ? a : a / b;
    }

    // ---------- Gizmos ----------

    private void OnDrawGizmosSelected()
    {
        // Configuraciones de altura
        Gizmos.color = Color.cyan;
        DrawSlot(lowSlot);
        DrawSlot(highSlot);

        // Puntos de agarre
        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(LeftGripPoint, 0.03f);
        Gizmos.DrawWireSphere(RightGripPoint, 0.03f);

        // Radio de interacción
        Gizmos.color = new Color(1f, 1f, 0f, 0.35f);
        Gizmos.DrawWireSphere(transform.position, interactRadius);
    }

    private void DrawSlot(Transform slot)
    {
        if (slot == null) return;
        Gizmos.DrawWireCube(slot.position, new Vector3(0.3f, 0.03f, 0.2f));
    }
}