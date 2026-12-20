using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

public class DemoResetter : MonoBehaviour
{
    [Header("Modo")]
    [Tooltip("true = recarga la escena (lo más fiable). false = restaura sin recargar.")]
    [SerializeField] private bool reloadScene = true;
    [Tooltip("OJO: tu RagdollController ya usa R como tecla de depuración. Usa otra aquí.")]
    [SerializeField] private KeyCode resetKey = KeyCode.F5;

    [Header("Reinicio sin recarga")]
    [SerializeField] private PlayerController player;
    [Tooltip("Tablet y cualquier otro objeto que deba volver a su sitio.")]
    [SerializeField] private Transform[] objectsToRestore;

    public UnityEvent onBeforeReset;
    public UnityEvent onAfterReset;   // aquí: reset interno de TabletPickupController, peso de layers...

    private struct Snapshot
    {
        public Transform t, parent;
        public Vector3 localPos, localScale;
        public Quaternion localRot;
    }

    private readonly List<Snapshot> snapshots = new List<Snapshot>();
    private Vector3 startPos;
    private Quaternion startRot;

    private PlayerStateMachine state;
    private PlayerInputReader input;
    private PlayerAnimatorBridge bridge;
    private RagdollRecovery recovery;
    private LedgeController ledge;
    private TabletPickupController pickup;
    private Animator animator;
    private RigBuilder rigBuilder;

    private void Start()
    {
        if (player)
        {
            startPos = player.transform.position;
            startRot = player.transform.rotation;

            state = player.GetComponent<PlayerStateMachine>();
            input = player.GetComponent<PlayerInputReader>();
            bridge = player.GetComponent<PlayerAnimatorBridge>();
            recovery = player.GetComponent<RagdollRecovery>();
            ledge = player.GetComponent<LedgeController>();
            pickup = player.GetComponent<TabletPickupController>();
            animator = player.GetComponentInChildren<Animator>(true);
            rigBuilder = player.GetComponentInChildren<RigBuilder>(true);
        }

        foreach (var t in objectsToRestore)
        {
            if (!t) continue;
            snapshots.Add(new Snapshot
            {
                t = t,
                parent = t.parent,
                localPos = t.localPosition,
                localRot = t.localRotation,
                localScale = t.localScale
            });
        }
    }

    private void Update()
    {
        if (resetKey != KeyCode.None && Input.GetKeyDown(resetKey)) ResetDemo();
    }

    public void ResetDemo()
    {
        if (reloadScene)
        {
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
            return;
        }
        if (!player) return;

        onBeforeReset.Invoke();

        // Cortar lo que esté en curso
        if (ledge != null && (state.Current == PlayerState.Hanging || state.Current == PlayerState.Climbing))
            ledge.CancelAndRelease();
        if (pickup != null && pickup.IsBusy)
            pickup.AbortPickup();
        if (recovery != null) recovery.ForceCancel();   // deja el CharacterController apagado

        foreach (var s in snapshots)
        {
            s.t.SetParent(s.parent, false);
            s.t.localPosition = s.localPos;
            s.t.localRotation = s.localRot;
            s.t.localScale = s.localScale;

            if (s.t.TryGetComponent<Rigidbody>(out var rb) && !rb.isKinematic)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
        }

        // Jugador
        player.TeleportTo(startPos, startRot);
        player.SetControllerEnabled(true);
        input.SetBlocked(false);
        if (bridge) bridge.ResetExtraParameters();
        if (animator)
        {
            animator.Rebind();
            animator.Update(0f);
        }
        if (rigBuilder) rigBuilder.Build();   // Rebind rompe el rig si no se reconstruye
        state.SetState(PlayerState.Grounded);

        onAfterReset.Invoke();
    }
}