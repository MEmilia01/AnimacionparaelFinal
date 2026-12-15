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
    [Tooltip("Hijo de la mano (LeftHand o RightHand). Opcional pero recomendado.")]
    [SerializeField] private Transform handSocket;

    [Header("Offsets de acoplado (normalmente 0 si el socket ya está bien colocado)")]
    [SerializeField] private Vector3 backLocalPosition = Vector3.zero;
    [SerializeField] private Vector3 backLocalEuler = Vector3.zero;
    [SerializeField] private Vector3 handLocalPosition = Vector3.zero;
    [SerializeField] private Vector3 handLocalEuler = Vector3.zero;

    [Header("Recogida (segundos)")]
    [Tooltip("Tiempo que tarda en girarse hacia la tablet.")]
    [SerializeField] private float turnDuration = 0.25f;
    [Tooltip("Segundos desde que empieza 'Picking Up' hasta que la mano toca la tablet.")]
    [SerializeField] private float grabDelay = 1.0f;
    [Tooltip("Segundos entre el agarre y guardarla en la espalda.")]
    [SerializeField] private float stowDelay = 0.8f;
    [Tooltip("Duración total de la recogida (igual a la duración del clip 'Picking Up').")]
    [SerializeField] private float pickupDuration = 2.5f;
    [Tooltip("Velocidad máxima (m/s) a la que se puede iniciar la recogida.")]
    [SerializeField] private float maxSpeedToPickup = 0.5f;

    [Header("Consulta")]
    [Tooltip("Segundos quieto antes de sacar la tablet.")]
    [SerializeField] private float idleTimeToRead = 1.0f;
    [Tooltip("Por debajo de esta velocidad (m/s) se considera 'quieto'.")]
    [SerializeField] private float stillSpeedThreshold = 0.1f;
    [Tooltip("Velocidad a la que sube y baja el peso de la layer (peso por segundo).")]
    [SerializeField] private float layerBlendSpeed = 5f;

    [Header("Interfaz")]
    [SerializeField] private bool showPrompt = true;


    public bool HasTablet { get; private set; }
    public bool IsReading { get; private set; }
    public bool IsBusy { get; private set; }

    public TabletInteractable NearbyTablet { get; private set; }

    public TabletInteractable CarriedTablet { get; private set; }

    public event Action<TabletInteractable> OnPickupStarted;
    public event Action<TabletInteractable> OnTabletGrabbed;
    public event Action OnPickupFinished;


    private PlayerController controller;
    private PlayerStateMachine state;
    private PlayerInputReader input;
    private PlayerAnimatorBridge bridge;

    private float layerWeight;
    private float targetWeight;
    private float idleTimer;
    private bool pendingStow;
    private GUIStyle promptStyle;

    private void Awake()
    {
        controller = GetComponent<PlayerController>();
        state = GetComponent<PlayerStateMachine>();
        input = GetComponent<PlayerInputReader>();
        bridge = GetComponent<PlayerAnimatorBridge>();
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
                CarriedTablet.AttachTo(backSocket, backLocalPosition, backLocalEuler);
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

        state.SetState(PlayerState.PickingUp);
        controller.ResetMotion();

        targetWeight = 1f;
        bridge.TriggerPickUp();
        OnPickupStarted?.Invoke(tablet);

        Quaternion startRot = transform.rotation;
        Vector3 dir = tablet.transform.position - transform.position;
        dir.y = 0f;
        Quaternion endRot = dir.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(dir.normalized) : startRot;

        float elapsed = 0f;
        while (elapsed < grabDelay)
        {
            elapsed += Time.deltaTime;
            if (turnDuration > 0f)
                transform.rotation = Quaternion.Slerp(startRot, endRot, Mathf.SmoothStep(0f, 1f, elapsed / turnDuration));
            yield return null;
        }
        transform.rotation = endRot;

        float used = grabDelay;
        if (handSocket != null)
        {
            tablet.AttachTo(handSocket, handLocalPosition, handLocalEuler);
            OnTabletGrabbed?.Invoke(tablet);

            yield return new WaitForSeconds(stowDelay);
            used += stowDelay;
        }
        else
        {
            OnTabletGrabbed?.Invoke(tablet);
        }

        tablet.AttachTo(backSocket, backLocalPosition, backLocalEuler);

        float remaining = pickupDuration - used;
        if (remaining > 0f) yield return new WaitForSeconds(remaining);

        targetWeight = 0f;
        HasTablet = true;
        idleTimer = 0f;
        IsBusy = false;
        state.SetState(PlayerState.Grounded);
        OnPickupFinished?.Invoke();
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
            CarriedTablet.AttachTo(handSocket, handLocalPosition, handLocalEuler);

        bridge.SetReading(true);
        targetWeight = 1f;
    }

    private void StopReading()
    {
        IsReading = false;
        bridge.SetReading(false);
        targetWeight = 0f;
        pendingStow = true;  
    }


    public void ResetState()
    {
        StopAllCoroutines();

        IsBusy = false;
        HasTablet = false;
        IsReading = false;
        pendingStow = false;
        idleTimer = 0f;
        targetWeight = 0f;
        layerWeight = 0f;

        bridge.ResetExtraParameters();

        if (CarriedTablet != null) CarriedTablet.ResetTablet();
        CarriedTablet = null;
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