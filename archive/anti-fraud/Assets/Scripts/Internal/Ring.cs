using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class Ring : MonoBehaviour
{
    public LineRenderer lineRenderer;

    private void Awake()
    {
        lineRenderer = GetComponent<LineRenderer>();
    }
    public void SummonCircle(double r, Vector3 vec)
    {
        lineRenderer.enabled = true;
        int segments = 36;
        lineRenderer.positionCount = segments;
        for (int i = 0; i < segments; i++)
        {
            float angle = i * Mathf.PI * 2 / segments;
            float x = vec.x + Mathf.Cos(angle) * (float)r;
            float z = vec.z + Mathf.Sin(angle) * (float)r;
            lineRenderer.SetPosition(i, new Vector3(x, 0.6f, z));
        }
    }
    public void ShutCircle()
    {
        lineRenderer.enabled = false;
    }
}
