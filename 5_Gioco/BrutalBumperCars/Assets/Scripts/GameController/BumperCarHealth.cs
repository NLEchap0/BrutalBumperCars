using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(BumperCarController))]
public class BumperCarHealth : MonoBehaviour
{
    // --- REGISTRO GLOBALE PER UI ESTERNE ---
    private static readonly List<BumperCarHealth> activeCars = new List<BumperCarHealth>();
    public static IReadOnlyList<BumperCarHealth> AllCars => activeCars;

    public static event Action<BumperCarHealth> OnCarRegistered;
    public static event Action<BumperCarHealth> OnCarUnregistered;
    public static event Action<BumperCarHealth, float, float> OnAnyCarHealthChanged;

    [Header("Identità UI")]
    [SerializeField] private string playerName = "Player";
    [SerializeField] private Color playerColor = Color.white;

    [Header("Impostazioni Salute")]
    [SerializeField] private float maxHealth = 100f;
    [SerializeField] private float damageCooldown = 0.4f;

    [Header("Impostazioni Respawn")]
    [SerializeField] private bool autoRespawnOnDeath = true;
    [SerializeField] private float respawnDelay = 1.5f;
    [SerializeField] private float postRespawnInvulnerability = 1.5f;

    [Header("Impostazioni Danno da Collisione")]
    [SerializeField] private float minimumImpactSpeed = 4f;
    [SerializeField] private float speedToDamageMultiplier = 3.5f;
    [SerializeField] private float tieSpeedThreshold = 0.5f;

    private Rigidbody vehicleRigidbody;
    private BumperCarController carController;

    private Vector3 spawnPosition;
    private Quaternion spawnRotation;

    private float currentHealth;
    private float lastDamageTimestamp = float.NegativeInfinity;
    private float invulnerableUntilTimestamp = float.NegativeInfinity;
    private Vector3 lastPhysicsVelocity;
    private Coroutine respawnCoroutine;

    public string PlayerName => string.IsNullOrWhiteSpace(playerName) ? gameObject.name : playerName;
    public Color PlayerColor => playerColor;
    public float CurrentHealth => currentHealth;
    public float MaxHealth => maxHealth;
    public float NormalizedHealth => maxHealth > 0f ? currentHealth / maxHealth : 0f;
    public bool IsDead => currentHealth <= 0f;

    public event Action<float, float> OnHealthChanged;
    public event Action OnVehicleDestroyed;
    public event Action OnVehicleRespawned;

    private void Awake()
    {
        vehicleRigidbody = GetComponent<Rigidbody>();
        carController = GetComponent<BumperCarController>();

        spawnPosition = transform.position;
        spawnRotation = transform.rotation;
        currentHealth = maxHealth;
    }

    private void OnEnable()
    {
        if (!activeCars.Contains(this))
        {
            activeCars.Add(this);
            OnCarRegistered?.Invoke(this);
        }
    }

    private void OnDisable()
    {
        if (respawnCoroutine != null)
        {
            StopCoroutine(respawnCoroutine);
            respawnCoroutine = null;
        }

        if (activeCars.Remove(this))
            OnCarUnregistered?.Invoke(this);
    }

    private void FixedUpdate()
    {
        lastPhysicsVelocity = vehicleRigidbody.linearVelocity;
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (IsDead || collision.rigidbody == null)
            return;

        if (!collision.rigidbody.TryGetComponent(out BumperCarHealth otherCar))
            return;

        if (otherCar.IsDead || GetInstanceID() > otherCar.GetInstanceID())
            return;

        ResolveCarVsCarCollision(this, otherCar);
    }

    private static void ResolveCarVsCarCollision(BumperCarHealth carA, BumperCarHealth carB)
    {
        Vector3 centerOfMassA = carA.vehicleRigidbody.worldCenterOfMass;
        Vector3 centerOfMassB = carB.vehicleRigidbody.worldCenterOfMass;

        Vector3 dirAtoB = (centerOfMassB - centerOfMassA).normalized;
        Vector3 dirBtoA = -dirAtoB;

        float speedATowardB = Mathf.Max(0f, Vector3.Dot(carA.lastPhysicsVelocity, dirAtoB));
        float speedBTowardA = Mathf.Max(0f, Vector3.Dot(carB.lastPhysicsVelocity, dirBtoA));

        float speedDifference = Mathf.Abs(speedATowardB - speedBTowardA);
        if (speedDifference < carA.tieSpeedThreshold)
            return;

        BumperCarHealth attacker = speedATowardB > speedBTowardA ? carA : carB;
        BumperCarHealth defender = attacker == carA ? carB : carA;
        float attackerImpactSpeed = Mathf.Max(speedATowardB, speedBTowardA);

        if (attackerImpactSpeed < attacker.minimumImpactSpeed)
            return;

        float calculatedDamage = speedDifference * attacker.speedToDamageMultiplier;
        defender.TakeDamage(calculatedDamage);
    }

    public void TakeDamage(float amount)
    {
        if (IsDead || amount <= 0f)
            return;

        if (Time.time < invulnerableUntilTimestamp)
            return;

        if (Time.time - lastDamageTimestamp < damageCooldown)
            return;

        lastDamageTimestamp = Time.time;
        currentHealth = Mathf.Clamp(currentHealth - amount, 0f, maxHealth);
        NotifyHealthChanged();

        if (IsDead)
            HandleDeath();
    }

    private void HandleDeath()
    {
        OnVehicleDestroyed?.Invoke();

        if (autoRespawnOnDeath && respawnCoroutine == null)
            respawnCoroutine = StartCoroutine(RespawnRoutine());
    }

    private IEnumerator RespawnRoutine()
    {
        if (respawnDelay > 0f)
            yield return new WaitForSeconds(respawnDelay);

        RespawnNow();
        respawnCoroutine = null;
    }

    public void RespawnNow()
    {
        // Resetta posizione, rotazione, velocità e stati interni tramite il tuo controller
        carController.ResetForEpisode(spawnPosition, spawnRotation);
        ResetHealth();
        invulnerableUntilTimestamp = Time.time + postRespawnInvulnerability;
        OnVehicleRespawned?.Invoke();
    }

    public void SetSpawnPoint(Vector3 newPosition, Quaternion newRotation)
    {
        spawnPosition = newPosition;
        spawnRotation = newRotation;
    }

    public void ResetHealth()
    {
        currentHealth = maxHealth;
        lastDamageTimestamp = float.NegativeInfinity;
        NotifyHealthChanged();
    }

    public void SetPlayerIdentity(string displayName, Color color)
    {
        playerName = displayName;
        playerColor = color;
    }

    private void NotifyHealthChanged()
    {
        OnHealthChanged?.Invoke(currentHealth, maxHealth);
        OnAnyCarHealthChanged?.Invoke(this, currentHealth, maxHealth);
    }
}