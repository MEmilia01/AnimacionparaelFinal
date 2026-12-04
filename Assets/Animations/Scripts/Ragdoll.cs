using System.Collections;
using UnityEngine;

public class Ragdoll : MonoBehaviour
{
    Transform hiptransf;
    Animator animacioncontrol;

    Rigidbody[] ragdollrb;
    Collider[] ragdollcollider;
    bool rgdollactive = false;

    void Start()
    {
        ragdollrb = hiptransf.GetComponentsInChildren<Rigidbody>();
        ragdollcollider = hiptransf.GetComponentsInChildren<Collider>();
        controlragdoll(rgdollactive);
        StartCoroutine(cambiarcorrutina());
    }
    IEnumerator cambiarcorrutina()
    {
        while (true)
        {
            yield return new WaitForSeconds(5.0f);
            rgdollactive = !rgdollactive;
            controlragdoll(rgdollactive);
        }
    }

    void controlragdoll(bool active)
    {
        animacioncontrol.enabled = !active;
        foreach (Rigidbody rb in ragdollrb)
        {
            rb.isKinematic = !active;
            rb.useGravity = active;
        }
        foreach(Collider col in ragdollcollider)
        {
            col.enabled = active;
        }
    }
}
