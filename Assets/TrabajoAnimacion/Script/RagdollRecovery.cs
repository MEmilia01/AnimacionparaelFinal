using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(RagdollController))]
[RequireComponent(typeof(PlayerController))]
[RequireComponent(typeof(PlayerStateMachine))]
[RequireComponent(typeof(PlayerInputReader))]
public class RagdollRecovery : MonoBehaviour
{
    [Header("Referencias")]
    [Tooltip("Animator del Model. Si se deja vacío se busca solo.")]
    [SerializeField] private Animator animator;

    [Header("Detección de reposo")]
    [SerializeField] private float minRagdollTime = 1.5f;
    [SerializeField] private float maxRagdollTime = 10f;    // seguro por si nunca se estabiliza
    [SerializeField] private float restLinearSpeed = 0.3f;
    [SerializeField] private float restAngularSpeed = 0.6f;
    [SerializeField] private float restStableTime = 0.7f;
    [SerializeField] private float supportDistance = 0.5f;  // distancia cadera-suelo para "apoyado"
    [SerializeField] private LayerMask groundMask = ~0;

    [Header("Recuperación")]
    [Tooltip("Nombres EXACTOS de los estados en el Animator Controller.")]
    [SerializeField] private string getUpFaceUpState = "GetUp_FaceUp";
    [SerializeField] private string getUpFaceDownState = "GetUp_FaceDown";
    [SerializeField] private float blendTime = 0.4f;
    [Tooltip("Ajuste fino de la orientación al levantarse (prueba 180 si sale girado).")]
    [SerializeField] private float yawOffsetFaceUp = 0f;
    [SerializeField] private float yawOffsetFaceDown = 0f;
    [SerializeField] private LayerMask obstacleMask = ~0;
    [SerializeField] private float groundClearance = 0.1f;
    [SerializeField] private float maxSearchRadius = 1f;
    [SerializeField] private bool logEvents = true;

    public bool IsRecovering => routine != null;

    private RagdollController ragdoll;
    private PlayerController controller;
    private PlayerStateMachine state;
    private PlayerInputReader input;

    private Transform hips, head, leftUpLeg, rightUpLeg;
    private Transform[] bones;
    private Quaternion[] savedRot, animRot;
    private Vector3 savedHipsPos;
    private bool blending, finishing;
    private float blendTimer;
    private Coroutine routine;

    private void Awake()
    {
        ragdoll = GetComponent<RagdollController>();
        controller = GetComponent<PlayerController>();
        state = GetComponent<PlayerStateMachine>();
        input = GetComponent<PlayerInputReader>();

        if (!animator) animator = GetComponentInChildren<Animator>(true);

        hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        head = animator.GetBoneTransform(HumanBodyBones.Head);
        leftUpLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        rightUpLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);

        var list = new List<Transform>();
        for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
        {
            Transform t = animator.GetBoneTransform((HumanBodyBones)i);
            if (t) list.Add(t);
        }
        bones = list.ToArray();
        savedRot = new Quaternion[bones.Length];
        animRot = new Quaternion[bones.Length];
    }

    private void OnEnable()
    {
        ragdoll.OnRagdollEnabled += HandleRagdollEnabled;
        ragdoll.OnRagdollDisabled += HandleRagdollDisabled;
    }

    private void OnDisable()
    {
        ragdoll.OnRagdollEnabled -= HandleRagdollEnabled;
        ragdoll.OnRagdollDisabled -= HandleRagdollDisabled;
    }

    // ---------- Eventos de tu RagdollController ----------
    private void HandleRagdollEnabled()
    {
        StopRoutine();
        routine = StartCoroutine(Routine());
    }

    private void HandleRagdollDisabled()
    {
        if (!finishing) StopRoutine();
    }

    private void StopRoutine()
    {
        if (routine != null) StopCoroutine(routine);
        routine = null;
        blending = false;
    }

    private IEnumerator Routine()
    {
        yield return WaitForRest();

        bool faceUp = IsFaceUp();
        state.SetState(PlayerState.Recovering);
        if (logEvents) Debug.Log($"[RagdollRecovery] En reposo ({(faceUp ? "boca arriba" : "boca abajo")}). Levantando.", this);

        Vector3 bodyDir = Vector3.ProjectOnPlane(head.position - hips.position, Vector3.up);
        if (bodyDir.sqrMagnitude < 0.01f) bodyDir = transform.forward;
        bodyDir.Normalize();
        Vector3 facing = faceUp ? -bodyDir : bodyDir;
        float yaw = faceUp ? yawOffsetFaceUp : yawOffsetFaceDown;
        Quaternion newRot = Quaternion.LookRotation(facing, Vector3.up) * Quaternion.Euler(0f, yaw, 0f);
        Vector3 newPos = FindFreePosition(GroundPointUnderHips() + Vector3.up * 0.05f);

        ragdoll.DisablePhysics();
        controller.TeleportTo(newPos, newRot);
        controller.SetControllerEnabled(false);   // por si TeleportTo lo reactiva

        for (int i = 0; i < bones.Length; i++) savedRot[i] = bones[i].rotation;
        savedHipsPos = hips.position;

        ragdoll.RestoreAnimation();
        animator.Play(faceUp ? getUpFaceUpState : getUpFaceDownState, 0, 0f);
        animator.Update(0f);
        blendTimer = 0f;
        blending = true;

        float len = animator.GetCurrentAnimatorStateInfo(0).length;
        if (len < 0.1f) len = 2f;
        yield return new WaitForSeconds(Mathf.Max(len * 0.95f, blendTime));

        float wait = 0f;
        while (!CapsuleFree(transform.position) && wait < 2f)
        {
            wait += Time.deltaTime;
            yield return null;
        }

        finishing = true;
        controller.SetControllerEnabled(true);
        input.SetBlocked(false);
        state.SetState(PlayerState.Grounded);
        ragdoll.NotifyRagdollFinished();
        finishing = false;
        routine = null;

        if (logEvents) Debug.Log("[RagdollRecovery] Recuperación completada.", this);
    }

    private IEnumerator WaitForRest()
    {
        float elapsed = 0f, still = 0f;
        float lin2 = restLinearSpeed * restLinearSpeed;
        float ang2 = restAngularSpeed * restAngularSpeed;
        IReadOnlyList<Rigidbody> bodies = ragdoll.Bodies;

        while (elapsed < maxRagdollTime && (elapsed < minRagdollTime || still < restStableTime))
        {
            yield return new WaitForFixedUpdate();
            float dt = Time.fixedDeltaTime;
            elapsed += dt;

            bool slow = true;
            for (int i = 0; i < bodies.Count; i++)
            {
                if (bodies[i].linearVelocity.sqrMagnitude > lin2 ||
                    bodies[i].angularVelocity.sqrMagnitude > ang2)
                { slow = false; break; }
            }

            bool supported = RaycastGround(hips.position, supportDistance, out _);
            still = (slow && supported) ? still + dt : 0f;
        }
    }

    private bool IsFaceUp()
    {
        Vector3 lateral = rightUpLeg.position - leftUpLeg.position;
        Vector3 bodyUp = head.position - hips.position;
        Vector3 front = Vector3.Cross(lateral, bodyUp).normalized;
        return Vector3.Dot(front, Vector3.up) > 0f;
    }

    private bool RaycastGround(Vector3 origin, float distance, out RaycastHit best)
    {
        best = default;
        bool found = false;
        float min = float.MaxValue;
        var hits = Physics.RaycastAll(origin, Vector3.down, distance, groundMask, QueryTriggerInteraction.Ignore);
        foreach (var h in hits)
        {
            if (h.transform.IsChildOf(transform)) continue;
            if (h.distance < min) { min = h.distance; best = h; found = true; }
        }
        return found;
    }

    private Vector3 GroundPointUnderHips()
    {
        if (RaycastGround(hips.position + Vector3.up * 0.5f, 3f, out RaycastHit hit)) return hit.point;
        return new Vector3(hips.position.x, transform.position.y, hips.position.z);
    }

    private bool CapsuleFree(Vector3 rootPos)
    {
        CharacterController cc = controller.Controller;
        float r = cc.radius * 0.95f;
        Vector3 c = rootPos + cc.center;
        float half = Mathf.Max(cc.height * 0.5f - cc.radius, 0f);
        Vector3 p1 = c + Vector3.down * half + Vector3.up * groundClearance;
        Vector3 p2 = c + Vector3.up * half;
        return !Physics.CheckCapsule(p1, p2, r, obstacleMask, QueryTriggerInteraction.Ignore);
    }

    private Vector3 FindFreePosition(Vector3 desired)
    {
        if (CapsuleFree(desired)) return desired;
        for (float radius = 0.25f; radius <= maxSearchRadius; radius += 0.25f)
        {
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI * 0.25f;
                Vector3 candidate = desired + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius;
                if (CapsuleFree(candidate)) return candidate;
            }
        }
        return desired;
    }

    private void LateUpdate()
    {
        if (!blending) return;

        blendTimer += Time.deltaTime;
        float k = Mathf.Clamp01(blendTimer / Mathf.Max(blendTime, 0.01f));
        float w = 1f - Mathf.SmoothStep(0f, 1f, k);   // peso de la pose física guardada

        Vector3 animHipsPos = hips.position;
        for (int i = 0; i < bones.Length; i++) animRot[i] = bones[i].rotation;

        hips.position = Vector3.Lerp(animHipsPos, savedHipsPos, w);
        for (int i = 0; i < bones.Length; i++)
            bones[i].rotation = Quaternion.Slerp(animRot[i], savedRot[i], w);

        if (k >= 1f) blending = false;
    }

    public void ForceCancel()
    {
        StopRoutine();
        ragdoll.DisablePhysics();
        ragdoll.RestoreAnimation();
        controller.SetControllerEnabled(false);
    }
}