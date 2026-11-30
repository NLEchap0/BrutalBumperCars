using System;
using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(BumperCarController))]
public class BumperCarHealth : MonoBehaviour
{
    [Header("Impostazioni Salute")]
    [SerializeField] private float maxHealth = 100f;
    [SerializeField] private float damageCooldown = 0.4f;

    [Header("Impostazioni Danno da Collisione")]
    [Tooltip("Velocità minima (m/s) verso il centro dell'avversario per infliggere danno.")]
    [SerializeField] private float minimumImpactSpeed = 4f;
    [Tooltip("Moltiplicatore applicato alla differenza di velocità per calcolare i danni.")]
    [SerializeField] private float speedToDamageMultiplier = 3.5f;
    [Tooltip("Soglia minima di differenza di velocità per evitare danni su impatti perfettamente pari.")]
    [SerializeField] private float tieSpeedThreshold = 0.5f;

    private Rigidbody vehicleRigidbody;
    private BumperCarController carController;

    private float currentHealth;
    private float lastDamageTimestamp = float.NegativeInfinity;
    private Vector3 lastPhysicsVelocity;

    public float CurrentHealth => currentHealth;
    public float MaxHealth => maxHealth;
    public bool IsDead => currentHealth <= 0f;

    public event Action<float, float> OnHealthChanged; // (currentHealth, maxHealth)
    public event Action OnVehicleDestroyed;

    private void Awake()
    {
        vehicleRigidbody = GetComponent<Rigidbody>();
        carController = GetComponent<BumperCarController>();
        currentHealth = maxHealth;
    }

    private void FixedUpdate()
    {
        // Salva la velocità prima che la risoluzione fisica dell'impatto la alteri
        lastPhysicsVelocity = vehicleRigidbody.linearVelocity;
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (IsDead || collision.rigidbody == null)
            return;

        if (!collision.rigidbody.TryGetComponent(out BumperCarHealth otherCar))
            return;

        if (otherCar.IsDead)
            return;

        // Evita che entrambi i veicoli eseguano il calcolo nello stesso impatto:
        // solo quello con InstanceID minore arbitra lo scontro.
        if (GetInstanceID() > otherCar.GetInstanceID())
            return;

        ResolveCarVsCarCollision(this, otherCar);
    }

    private static void ResolveCarVsCarCollision(BumperCarHealth carA, BumperCarHealth carB)
    {
        // 1. Calcolo dei centri di massa nel mondo
        Vector3 centerOfMassA = carA.vehicleRigidbody.worldCenterOfMass;
        Vector3 centerOfMassB = carB.vehicleRigidbody.worldCenterOfMass;

        // 2. Direzioni normalizzate da un centro di massa verso l'altro
        Vector3 dirAtoB = (centerOfMassB - centerOfMassA).normalized;
        Vector3 dirBtoA = -dirAtoB;

        // 3. Proiezione della velocità di ogni auto verso il centro di massa dell'altra
        float speedATowardB = Mathf.Max(0f, Vector3.Dot(carA.lastPhysicsVelocity, dirAtoB));
        float speedBTowardA = Mathf.Max(0f, Vector3.Dot(carB.lastPhysicsVelocity, dirBtoA));

        float speedDifference = Mathf.Abs(speedATowardB - speedBTowardA);

        // Se la differenza è trascurabile (es. scontro frontale identico), nessuno subisce danno
        if (speedDifference < carA.tieSpeedThreshold)
            return;

        // 4. Determina attaccante (velocità maggiore verso il centro avversario) e difensore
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

        if (Time.time - lastDamageTimestamp < damageCooldown)
            return;

        lastDamageTimestamp = Time.time;
        currentHealth = Mathf.Clamp(currentHealth - amount, 0f, maxHealth);
        OnHealthChanged?.Invoke(currentHealth, maxHealth);

        if (IsDead)
            HandleDestruction();
    }

    public void ResetHealth()
    {
        currentHealth = maxHealth;
        lastDamageTimestamp = float.NegativeInfinity;
        OnHealthChanged?.Invoke(currentHealth, maxHealth);
    }

    private void HandleDestruction()
    {
        OnVehicleDestroyed?.Invoke();
        // Esempio di integrazione con il tuo controller esistente per respawnare l'auto:
        // ResetHealth();
        // carController.ResetForEpisode(spawnPosition, spawnRotation);
    }
}