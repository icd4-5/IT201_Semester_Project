
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public class WhackAMoleGame : MonoBehaviour
{
    [Header("Assign the empty parent with 9 children")]
    public Transform holesParent;
    public GameObject molePrefab;

    [Header("Mole movement")]
    public float hiddenDepth = 1f;
    public float visibleHeight = 0.05f;
    public float riseTime = 0.18f;
    public float visibleTime = 0.9f;
    public float fallTime = 0.18f;
    public float timeBetweenMoles = 0.2f;
    public float moleScale = 1f;

    [Header("Clicking")]
    public float maxHitDistance = 25f;

    private readonly List<Transform> holes = new List<Transform>();
    private WhackAMoleSession session;
    private Camera gameCamera;
    [Header("Sprint 2 Settings")]
    public bool multiMoleMode;
    private bool roundActive;
    private readonly List<MoleTarget> activeMoles = new List<MoleTarget>();

    // Each target has its own hit state and reserved hole.
    private class MoleTarget
    {
        public GameObject obj;
        public bool canBeHit;
        public bool wasHit;
        public int holeIndex = -1;
        public int lastHole = -1;
    }

    public void SetDifficulty(int difficulty)
    {
        if (roundActive) return;
        switch (difficulty)
        {
            case 0: visibleTime = 1.5f; timeBetweenMoles = 0.5f; break;
            case 1: visibleTime = 0.9f; timeBetweenMoles = 0.2f; break;
            case 2: visibleTime = 0.45f; timeBetweenMoles = 0.1f; break;
        }
    }

    public void SetMultiMoleMode(bool enabled)
    {
        if (!roundActive) multiMoleMode = enabled;
    }

    public bool IsConfigured()
    {
        FindHoles();
        return holes.Count > 0 && molePrefab != null;
    }

    private void FindHoles()
    {
        holes.Clear();

        if (holesParent == null)
            return;

        for (int i = 0; i < holesParent.childCount; i++)
            holes.Add(holesParent.GetChild(i));
    }

    public void BeginRound(WhackAMoleSession owner, Camera cameraToUse)
    {
        EndRound();

        if (!IsConfigured() || owner == null || cameraToUse == null)
        {
            Debug.LogError(
                "WhackAMoleGame: Assign Holes Parent, Mole Prefab, and Player Camera.",
                this);
            return;
        }

        session = owner;
        gameCamera = cameraToUse;
        // Instantiate one or two targets and run independent spawn cycles.
        int count = Mathf.Clamp(multiMoleMode ? 2 : 1, 1, holes.Count);
        roundActive = true;
        for (int i = 0; i < count; i++)
        {
            MoleTarget mole = new MoleTarget();
            mole.obj = Instantiate(molePrefab);
            mole.obj.name = "ActiveMole_" + (i + 1);
            mole.obj.transform.localScale *= Mathf.Max(0.01f, moleScale);
            AddHitColliderIfNeeded(mole.obj);
            mole.obj.SetActive(false);
            activeMoles.Add(mole);
        }
        foreach (MoleTarget mole in activeMoles)
            StartCoroutine(RunMole(mole));
    }

    public void EndRound()
    {
        roundActive = false;
        StopAllCoroutines();
        foreach (MoleTarget mole in activeMoles)
        {
            if (mole.obj == null) continue;
            mole.obj.SetActive(false);
            Destroy(mole.obj);
        }
        activeMoles.Clear();
    }

    private void OnDisable()
    {
        EndRound();
    }

    private void Update()
    {
        if (!roundActive || session == null || !session.RoundIsRunning ||
            gameCamera == null || Mouse.current == null)
            return;

        if (Cursor.lockState != CursorLockMode.Locked ||
            !Mouse.current.leftButton.wasPressedThisFrame)
            return;

        Physics.SyncTransforms();

        Ray ray = new Ray(
            gameCamera.transform.position,
            gameCamera.transform.forward);

        RaycastHit[] hits = Physics.RaycastAll(
            ray, maxHitDistance, ~0, QueryTriggerInteraction.Collide);

        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        foreach (RaycastHit hit in hits)
        {
            Transform target = hit.collider.transform;

            // Score at most once per appearance of each target.
            foreach (MoleTarget mole in activeMoles)
            {
                if (mole.obj == null) continue;
                if (target != mole.obj.transform && !target.IsChildOf(mole.obj.transform)) continue;
                if (mole.canBeHit && !mole.wasHit)
                {
                    mole.wasHit = true;
                    mole.canBeHit = false;
                    session.RegisterHit();
                }
                return;
            }

            // Ignore the board collider covering the holes.
            if (target == transform || target.IsChildOf(transform))
                continue;

            // Walls still block hits.
            if (!hit.collider.isTrigger)
                return;
        }
    }

    // Choose an unused hole, avoiding the previous hole when possible.
    private int GetAvailableHole(MoleTarget mole)
    {
        List<int> available = new List<int>();
        for (int i = 0; i < holes.Count; i++)
        {
            bool occupied = false;
            foreach (MoleTarget other in activeMoles)
                if (other.holeIndex == i) { occupied = true; break; }
            if (!occupied) available.Add(i);
        }
        if (available.Count == 0) return -1;
        if (available.Count > 1) available.Remove(mole.lastHole);
        return available[UnityEngine.Random.Range(0, available.Count)];
    }

    private IEnumerator RunMole(MoleTarget mole)
    {
        while (roundActive)
        {
            int nextHole = GetAvailableHole(mole);
            if (nextHole == -1) { yield return null; continue; }
            mole.holeIndex = nextHole;
            mole.lastHole = nextHole;
            Transform hole = holes[nextHole];

            Vector3 hiddenPosition =
                hole.position - Vector3.up * hiddenDepth;

            Vector3 shownPosition =
                hole.position + Vector3.up * visibleHeight;

            mole.obj.transform.SetPositionAndRotation(
                hiddenPosition, hole.rotation);

            mole.obj.SetActive(true);
            mole.canBeHit = false;
            mole.wasHit = false;

            yield return AnimateMole(
                mole,
                hiddenPosition, shownPosition, riseTime);

            if (!roundActive)
                yield break;

            mole.canBeHit = true;
            float remaining = visibleTime;

            while (roundActive && !mole.wasHit && remaining > 0f)
            {
                remaining -= Time.deltaTime;
                yield return null;
            }

            mole.canBeHit = false;

            yield return AnimateMole(
                mole,
                mole.obj.transform.position,
                hiddenPosition,
                fallTime);

            if (!roundActive)
                yield break;

            mole.obj.SetActive(false);
            mole.holeIndex = -1;

            if (timeBetweenMoles > 0f)
                yield return new WaitForSeconds(timeBetweenMoles);
        }
    }

    private IEnumerator AnimateMole(
        MoleTarget mole,
        Vector3 from, Vector3 to, float duration)
    {
        duration = Mathf.Max(0.01f, duration);
        float elapsed = 0f;

        while (roundActive && elapsed < duration)
        {
            elapsed += Time.deltaTime;

            float t = Mathf.SmoothStep(
                0f, 1f, Mathf.Clamp01(elapsed / duration));

            mole.obj.transform.position = Vector3.Lerp(from, to, t);

            yield return null;
        }

        if (roundActive && mole.obj != null)
            mole.obj.transform.position = to;
    }

    private static void AddHitColliderIfNeeded(GameObject mole)
    {
        if (mole.GetComponentInChildren<Collider>() != null)
            return;

        Renderer[] renderers = mole.GetComponentsInChildren<Renderer>();

        if (renderers.Length == 0)
        {
            BoxCollider fallback = mole.AddComponent<BoxCollider>();
            fallback.center = new Vector3(0f, 0.5f, 0f);
            fallback.size = Vector3.one;
            fallback.isTrigger = true;
            return;
        }

        Bounds combined = renderers[0].bounds;

        for (int i = 1; i < renderers.Length; i++)
            combined.Encapsulate(renderers[i].bounds);

        Vector3 localCenter =
            mole.transform.InverseTransformPoint(combined.center);

        Vector3 worldSize = combined.size;
        Vector3 scale = mole.transform.lossyScale;

        BoxCollider collider = mole.AddComponent<BoxCollider>();
        collider.center = localCenter;

        collider.size = new Vector3(
            worldSize.x / Mathf.Max(0.001f, Mathf.Abs(scale.x)),
            worldSize.y / Mathf.Max(0.001f, Mathf.Abs(scale.y)),
            worldSize.z / Mathf.Max(0.001f, Mathf.Abs(scale.z))
        );

        collider.isTrigger = true;
    }
}
