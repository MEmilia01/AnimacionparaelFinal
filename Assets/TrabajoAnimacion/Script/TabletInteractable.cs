using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(BoxCollider))]
public class TabletInteractable : MonoBehaviour
{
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

    [Header("Tamaño")]
    [Tooltip("Ajusta el BoxCollider (que da el tamaño y los puntos de agarre) al mesh del objeto. " +
             "Útil para primitivas como la cápsula.")]
    [SerializeField] private bool autoFitBoxToMesh = true;


    public bool IsPickedUp { get; private set; }
    public bool IsHigh { get; private set; }
    public float InteractRadius => interactRadius;
    public float MaxReachHeight => maxReachHeight;

    public Vector3 Center => transform.TransformPoint(Box.center);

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

    public Vector3 LeftGripPoint => GripPoint(-1f);

    public Vector3 RightGripPoint => GripPoint(1f);


    private BoxCollider box;
    private BoxCollider Box => box != null ? box : (box = GetComponent<BoxCollider>());

    private Collider[] allColliders;
    private Transform originalParent;
    private Vector3 originalLocalScale;
    private Vector3 worldScaleWhileFree;
    private Coroutine smoothRoutine;

    private void Awake()
    {
        MeshFilter meshFilter = GetComponent<MeshFilter>();
        if (autoFitBoxToMesh && meshFilter != null && meshFilter.sharedMesh != null)
        {
            Box.center = meshFilter.sharedMesh.bounds.center;
            Box.size = meshFilter.sharedMesh.bounds.size;
        }

        allColliders = GetComponents<Collider>();
        foreach (Collider c in allColliders) c.isTrigger = true;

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

    /// <summary>Acopla al socket de golpe (teletransporte).</summary>
    public void AttachTo(Transform socket, Vector3 localPosition, Vector3 localEuler)
    {
        CancelSmooth();

        if (!IsPickedUp)
            worldScaleWhileFree = transform.lossyScale;

        IsPickedUp = true;
        SetCollidersEnabled(false);

        transform.SetParent(socket, false);

        Vector3 p = socket.lossyScale;
        transform.localScale = new Vector3(
            SafeDivide(worldScaleWhileFree.x, p.x),
            SafeDivide(worldScaleWhileFree.y, p.y),
            SafeDivide(worldScaleWhileFree.z, p.z));

        transform.localPosition = localPosition;
        transform.localRotation = Quaternion.Euler(localEuler);
    }

    /// <summary>
    /// Acopla al socket conservando la posición y rotación actuales en el mundo y las lleva
    /// suavemente a la pose local indicada. Evita el salto al pasar mesa -> mano -> espalda.
    /// </summary>
    public void AttachToSmooth(Transform socket, Vector3 localPosition, Vector3 localEuler, float duration)
    {
        if (duration <= 0.001f)
        {
            AttachTo(socket, localPosition, localEuler);
            return;
        }

        Vector3 startPos = transform.position;
        Quaternion startRot = transform.rotation;

        AttachTo(socket, localPosition, localEuler);        // coloca padre y escala
        transform.SetPositionAndRotation(startPos, startRot); // vuelve a donde estaba en el mundo

        smoothRoutine = StartCoroutine(SmoothToLocal(localPosition, Quaternion.Euler(localEuler), duration));
    }

    private IEnumerator SmoothToLocal(Vector3 targetPos, Quaternion targetRot, float duration)
    {
        Vector3 p0 = transform.localPosition;
        Quaternion r0 = transform.localRotation;
        float t = 0f;

        while (t < 1f)
        {
            t += Time.deltaTime / duration;
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));
            transform.localPosition = Vector3.Lerp(p0, targetPos, k);
            transform.localRotation = Quaternion.Slerp(r0, targetRot, k);
            yield return null;
        }

        transform.localPosition = targetPos;
        transform.localRotation = targetRot;
        smoothRoutine = null;
    }

    private void CancelSmooth()
    {
        if (smoothRoutine != null)
        {
            StopCoroutine(smoothRoutine);
            smoothRoutine = null;
        }
    }

    public void ResetTablet()
    {
        CancelSmooth();

        transform.SetParent(originalParent, true);
        transform.localScale = originalLocalScale;

        IsPickedUp = false;
        SetCollidersEnabled(true);
        ApplySlot();
    }


    private Vector3 GripPoint(float side)
    {
        Vector3 local = Box.center + new Vector3(side * Box.size.x * 0.5f, 0f, 0f);
        return transform.TransformPoint(local);
    }

    private void SetCollidersEnabled(bool value)
    {
        if (allColliders == null) return;
        foreach (Collider c in allColliders)
            if (c != null) c.enabled = value;
    }

    private static float SafeDivide(float a, float b)
    {
        return Mathf.Abs(b) < 1e-5f ? a : a / b;
    }


    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.cyan;
        DrawSlot(lowSlot);
        DrawSlot(highSlot);

        // Puntos de agarre
        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(LeftGripPoint, 0.03f);
        Gizmos.DrawWireSphere(RightGripPoint, 0.03f);

        Gizmos.color = new Color(1f, 1f, 0f, 0.35f);
        Gizmos.DrawWireSphere(transform.position, interactRadius);
    }

    private void DrawSlot(Transform slot)
    {
        if (slot == null) return;
        Gizmos.DrawWireCube(slot.position, new Vector3(0.3f, 0.03f, 0.2f));
    }
}