using System;
using System.Collections;
using UnityEngine;

[RequireComponent(typeof(PlayerController))]
[RequireComponent(typeof(PlayerStateMachine))]
[RequireComponent(typeof(PlayerInputReader))]
[RequireComponent(typeof(PlayerAnimatorBridge))]
public class TabletPickupController : MonoBehaviour
{
    [Header("Sockets (objetos vacíos hijos de huesos del Model)")]
    [Tooltip("Hijo del hueso Spine2/Chest, colocado en la espalda.")]
    [SerializeField] private Transform backSocket;
    [Tooltip("Hijo de la mano derecha (RightHand). Aquí va la tablet al cogerla y al consultarla.")]
    [SerializeField] private Transform handSocket;

    [Header("Offsets de acoplado (normalmente 0 si el socket ya está bien colocado)")]
    [SerializeField] private Vector3 backLocalPosition = Vector3.zero;
    [SerializeField] private Vector3 backLocalEuler = Vector3.zero;
    [SerializeField] private Vector3 handLocalPosition = Vector3.zero;
    [SerializeField] private Vector3 handLocalEuler = Vector3.zero;

    [Header("Recogida con IK (segundos)")]
    [Tooltip("Tiempo que tarda en girarse hacia la tablet.")]
    [SerializeField] private float turnDuration = 0.4f;
    [Tooltip("Tiempo que tardan las manos en llegar a la tablet.")]
    [SerializeField] private float reachDuration = 0.9f;
    [Tooltip("Tiempo extra máximo de espera a que las manos lleguen de verdad antes de agarrar igualmente.")]
    [SerializeField] private float reachGrace = 0.6f;
    [Tooltip("Lo que tarda la tablet en pasar de la mesa al socket de la mano.")]
    [SerializeField] private float grabBlendTime = 0.2f;
    [Tooltip("Pausa con la tablet ya en la mano antes de llevarla a la espalda.")]
    [SerializeField] private float holdTime = 0.2f;
    [Tooltip("Tiempo que tarda la mano en llevar la tablet hasta la espalda.")]
    [SerializeField] private float stowReachTime = 0.7f;
    [Tooltip("Lo que tarda la tablet en pasar de la mano al socket de la espalda (ajuste final).")]
    [SerializeField] private float stowBlendTime = 0.15f;
    [Tooltip("Velocidad máxima (m/s) a la que se puede iniciar la recogida.")]
    [SerializeField] private float maxSpeedToPickup = 0.5f;

    [Header("Posición al recoger")]
    [Tooltip("Distancia horizontal (m) a la que se coloca el personaje de la tablet para cogerla, " +
             "así los brazos llegan. 0 = no se mueve.")]
    [SerializeField] private float standDistance = 0.7f;
    [Tooltip("Velocidad (m/s) con la que se acerca a la tablet.")]
    [SerializeField] private float approachSpeed = 1.0f;

    [Header("Consulta")]
    [Tooltip("Segundos quieto antes de sacar la tablet.")]
    [SerializeField] private float idleTimeToRead = 1.0f;
    [Tooltip("Por debajo de esta velocidad (m/s) se considera 'quieto'.")]
    [SerializeField] private float stillSpeedThreshold = 0.1f;
    [Tooltip("Velocidad a la que sube y baja el peso de la layer (peso por segundo).")]
    [SerializeField] private float layerBlendSpeed = 5f;
    [Tooltip("Lo que tarda la tablet en pasar entre la espalda y la mano al consultar.")]
    [SerializeField] private float readBlendTime = 0.25f;

    [Header("Interfaz")]
    [SerializeField] private bool showPrompt = true;


    public bool HasTablet { get; private set; }
    public bool IsReading { get; private set; }
    public bool IsBusy { get; private set; }

    public float ReachDuration => reachDuration;
    public float StowReachTime => stowReachTime;

    public TabletInteractable NearbyTablet { get; private set; }
    public TabletInteractable CarriedTablet { get; private set; }

    public event Action<TabletInteractable> OnPickupStarted;   // empieza a extender las manos
    public event Action<TabletInteractable> OnTabletGrabbed;   // la tablet pasa a la mano
    public event Action<TabletInteractable> OnStowStarted;     // la mano la lleva a la espalda
    public event Action OnPickupFinished;                       // terminado (o abortado)


    private PlayerController controller;
    private PlayerStateMachine state;
    private PlayerInputReader input;
    private PlayerAnimatorBridge bridge;
    private TabletRigController rig;

    private float layerWeight;
    private float targetWeight;
    private float idleTimer;
    private bool pendingStow;
    private bool grabbedYet;
    private GUIStyle promptStyle;

    private void Awake()
    {
        controller = GetComponent<PlayerController>();
        state = GetComponent<PlayerStateMachine>();
        input = GetComponent<PlayerInputReader>();
        bridge = GetComponent<PlayerAnimatorBridge>();
        rig = GetComponent<TabletRigController>();
        ValidateSockets();
    }

    /// <summary>Pose (mundo) que debe tener la tablet cuando está guardada en la espalda.</summary>
    public void GetBackPose(out Vector3 position, out Quaternion rotation)
    {
        if (backSocket == null)
        {
            position = transform.position;
            rotation = transform.rotation;
            return;
        }

        position = backSocket.TransformPoint(backLocalPosition);
        rotation = backSocket.rotation * Quaternion.Euler(backLocalEuler);
    }

    private void ValidateSockets()
    {
        Animator anim = GetComponentInChildren<Animator>(true);
        if (anim == null || !anim.isHuman) return;

        Transform spine = anim.GetBoneTransform(HumanBodyBones.Spine);
        if (backSocket != null && spine != null && !backSocket.IsChildOf(spine))
        {
            string parentName = backSocket.parent != null ? backSocket.parent.name : "nada";
            Debug.LogWarning($"[TabletPickupController] El Back Socket no cuelga del torso. Ahora cuelga de '{parentName}'. " +
                             "Arrástralo a 'mixamorig:Spine2' (o Spine1/Spine).", this);
        }

        if (handSocket != null)
        {
            Transform rightHand = anim.GetBoneTransform(HumanBodyBones.RightHand);

            if (handSocket.parent != rightHand)
            {
                string parentName = handSocket.parent != null ? handSocket.parent.name : "nada";
                Debug.LogWarning($"[TabletPickupController] El Hand Socket debe colgar DIRECTAMENTE de la mano derecha " +
                                 $"(RightHand), pero cuelga de '{parentName}'.", this);
            }
        }
    }

    private void Update()
    {
        float dt = Time.deltaTime;

        UpdateNearby();

        if (!IsBusy)
        {
            if (!HasTablet) TryStartPickup();
            else UpdateReading(dt);
        }

        layerWeight = Mathf.MoveTowards(layerWeight, targetWeight, layerBlendSpeed * dt);
        bridge.SetUpperBodyWeight(layerWeight);

        if (pendingStow && layerWeight <= 0.5f)
        {
            pendingStow = false;
            if (CarriedTablet != null)
                CarriedTablet.AttachToSmooth(backSocket, backLocalPosition, backLocalEuler, readBlendTime);
        }
    }


    private void UpdateNearby()
    {
        NearbyTablet = null;
        if (IsBusy || HasTablet || state.Current != PlayerState.Grounded) return;

        Vector3 p = transform.position;
        float best = float.MaxValue;
        var tablets = TabletInteractable.All;

        for (int i = 0; i < tablets.Count; i++)
        {
            TabletInteractable tab = tablets[i];
            if (tab == null || tab.IsPickedUp) continue;

            Vector3 d = tab.transform.position - p;
            float dy = d.y;
            d.y = 0f;
            float dist = d.magnitude;

            if (dist > tab.InteractRadius) continue;
            if (dy < -0.2f || dy > tab.MaxReachHeight) continue;

            if (dist < best)
            {
                best = dist;
                NearbyTablet = tab;
            }
        }
    }


    private void TryStartPickup()
    {
        if (NearbyTablet == null || !input.InteractPressed) return;
        if (state.Current != PlayerState.Grounded) return;
        if (controller.RealHorizontalSpeed > maxSpeedToPickup) return;

        if (backSocket == null)
        {
            Debug.LogError("[TabletPickupController] Falta asignar el 'Back Socket' (hijo del hueso de la espalda).", this);
            return;
        }

        StartCoroutine(PickupRoutine(NearbyTablet));
    }

    private IEnumerator PickupRoutine(TabletInteractable tablet)
    {
        IsBusy = true;
        CarriedTablet = tablet;
        grabbedYet = false;

        state.SetState(PlayerState.PickingUp);
        controller.ResetMotion();

        // Sin clip: solo IK. El rig empieza a extender las manos.
        OnPickupStarted?.Invoke(tablet);

        Quaternion startRot = transform.rotation;
        Vector3 dir = tablet.transform.position - transform.position;
        dir.y = 0f;
        Quaternion endRot = dir.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(dir.normalized) : startRot;

        // 1) Giro + acercamiento + manos hacia la tablet
        float elapsed = 0f;
        while (true)
        {
            float dt = Time.deltaTime;
            elapsed += dt;

            if (turnDuration > 0f)
                transform.rotation = Quaternion.Slerp(startRot, endRot, Mathf.SmoothStep(0f, 1f, elapsed / turnDuration));

            ApproachTablet(tablet, dt);

            bool timeUp = elapsed >= reachDuration;
            bool reached = rig == null || rig.HandsReached;
            if (timeUp && (reached || elapsed >= reachDuration + reachGrace)) break;

            yield return null;
        }
        transform.rotation = endRot;

        // 2) Agarre: la tablet pasa a la MANO (conserva su pose para no dar salto)
        grabbedYet = true;

        if (handSocket != null)
        {
            tablet.AttachToSmooth(handSocket, handLocalPosition, handLocalEuler, grabBlendTime);
            OnTabletGrabbed?.Invoke(tablet);
            yield return new WaitForSeconds(grabBlendTime + holdTime);

            // 3) La mano lleva la tablet hasta la espalda
            OnStowStarted?.Invoke(tablet);
            yield return new WaitForSeconds(stowReachTime);
        }
        else
        {
            OnTabletGrabbed?.Invoke(tablet);
        }

        // 4) Solo ahora pasa al socket de la espalda (ajuste final mínimo)
        tablet.AttachToSmooth(backSocket, backLocalPosition, backLocalEuler, stowBlendTime);
        yield return new WaitForSeconds(stowBlendTime);

        HasTablet = true;
        idleTimer = 0f;
        IsBusy = false;
        state.SetState(PlayerState.Grounded);
        OnPickupFinished?.Invoke();
    }

    private void ApproachTablet(TabletInteractable tablet, float dt)
    {
        if (standDistance <= 0f) return;

        Vector3 toTablet = tablet.transform.position - transform.position;
        toTablet.y = 0f;
        float dist = toTablet.magnitude;
        if (dist <= standDistance + 0.02f) return;

        float step = Mathf.Min(approachSpeed * dt, dist - standDistance);
        controller.Controller.Move(toTablet.normalized * step);
    }

    public void AbortPickup()
    {
        if (!IsBusy) return;

        StopAllCoroutines();
        IsBusy = false;
        targetWeight = 0f;
        idleTimer = 0f;

        if (grabbedYet && CarriedTablet != null && backSocket != null)
        {
            CarriedTablet.AttachTo(backSocket, backLocalPosition, backLocalEuler);
            HasTablet = true;
        }
        else
        {
            CarriedTablet = null;
        }

        OnPickupFinished?.Invoke();   // el rig suelta las manos suavemente
    }


    private void UpdateReading(float dt)
    {
        bool still = state.Current == PlayerState.Grounded
                     && controller.RealHorizontalSpeed < stillSpeedThreshold
                     && input.Move.sqrMagnitude < 0.01f;

        if (still)
        {
            idleTimer += dt;
            if (!IsReading && idleTimer >= idleTimeToRead) StartReading();
        }
        else
        {
            idleTimer = 0f;
            if (IsReading) StopReading();
        }
    }

    private void StartReading()
    {
        IsReading = true;
        pendingStow = false;

        if (handSocket != null && CarriedTablet != null)
            CarriedTablet.AttachToSmooth(handSocket, handLocalPosition, handLocalEuler, readBlendTime);

        bridge.SetReading(true);
        targetWeight = 1f;
    }

    private void StopReading()
    {
        IsReading = false;
        bridge.SetReading(false);
        targetWeight = 0f;
        pendingStow = true;   // se guarda en la espalda cuando el peso baje
    }

    public void ResetState()
    {
        StopAllCoroutines();

        IsBusy = false;
        HasTablet = false;
        IsReading = false;
        pendingStow = false;
        grabbedYet = false;
        idleTimer = 0f;
        targetWeight = 0f;
        layerWeight = 0f;

        bridge.ResetExtraParameters();

        if (CarriedTablet != null) CarriedTablet.ResetTablet();
        CarriedTablet = null;
    }


    private void OnDrawGizmosSelected()
    {
        DrawSocketPreview(backSocket, backLocalPosition, backLocalEuler, new Color(0.2f, 0.6f, 1f, 1f));   // azul: espalda
        DrawSocketPreview(handSocket, handLocalPosition, handLocalEuler, new Color(0.2f, 1f, 0.4f, 1f));   // verde: mano
    }

    private static void DrawSocketPreview(Transform socket, Vector3 localPos, Vector3 localEuler, Color color)
    {
        if (socket == null) return;

        Matrix4x4 previous = Gizmos.matrix;
        Gizmos.matrix = Matrix4x4.TRS(
            socket.TransformPoint(localPos),
            socket.rotation * Quaternion.Euler(localEuler),
            Vector3.one);

        Gizmos.color = color;
        Gizmos.DrawWireCube(Vector3.zero, new Vector3(0.3f, 0.02f, 0.2f));
        Gizmos.matrix = previous;
    }

    private void OnGUI()
    {
        if (!showPrompt || NearbyTablet == null || IsBusy || HasTablet) return;

        if (promptStyle == null)
        {
            promptStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 22,
                fontStyle = FontStyle.Bold
            };
            promptStyle.normal.textColor = Color.white;
        }

        GUI.Label(new Rect(0f, Screen.height - 120f, Screen.width, 40f),
                  "Pulsa E para recoger la tablet", promptStyle);
    }
}