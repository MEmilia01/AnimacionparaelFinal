using System;
using UnityEngine;


public class AnimationEventReceiver : MonoBehaviour
{
    [Tooltip("Escribe en la consola cada evento recibido. Útil para comprobar que los clips los lanzan.")]
    [SerializeField] private bool logEvents = false;

    public event Action TabletGrab;
    public event Action TabletStow;
    public event Action PickupEnd;
    public event Action ClimbEnd;
    public event Action GetUpEnd;


    public void OnTabletGrab() { Raise(nameof(OnTabletGrab), TabletGrab); }
    public void OnTabletStow() { Raise(nameof(OnTabletStow), TabletStow); }
    public void OnPickupEnd() { Raise(nameof(OnPickupEnd), PickupEnd); }
    public void OnClimbEnd() { Raise(nameof(OnClimbEnd), ClimbEnd); }
    public void OnGetUpEnd() { Raise(nameof(OnGetUpEnd), GetUpEnd); }

    private void Raise(string eventName, Action handlers)
    {
        if (logEvents)
            Debug.Log($"[AnimationEventReceiver] Evento recibido: {eventName} (t = {Time.time:F2})", this);

        handlers?.Invoke();
    }
}