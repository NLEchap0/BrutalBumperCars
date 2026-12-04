using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using Unity.MLAgents.Policies;
using UnityEngine.InputSystem;

[RequireComponent(typeof(BumperCarController))]
[RequireComponent(typeof(BumperCarHealth))]
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(BehaviorParameters))]
[RequireComponent(typeof(DecisionRequester))]
public class BumperCarAgent : Agent
{
    [Header("Normalizzazione osservazioni")]
    [SerializeField, Min(0.1f)]
    private float referenceSpeed = 24f;

    [SerializeField, Min(0.1f)]
    private float referenceAngularSpeed = 3f;

    private BumperCarController car;
    private BumperCarHealth health;
    private Rigidbody body;

    private Vector3 initialPosition;
    private Quaternion initialRotation;

    private float lastThrottle;
    private float lastSteer;
    private bool lastDrift;

    [Header("Randomizzazione spawn (Training)")]
    [SerializeField] private bool randomizeSpawnYawInTraining = true;

    [Header("Ricompense - Movimento")]
    [SerializeField, Min(0.1f)]
    private float targetForwardSpeed = 20f;

    [SerializeField, Min(0f)]
    private float movementReward = 0.003f;

    [SerializeField, Min(0f)]
    private float reversePenalty = 0.0035f;

    [SerializeField, Min(0f)]
    private float stationarySpeedThreshold = 3.5f;

    [SerializeField, Min(0f)]
    private float stationaryPenalty = 0.004f;

    [Header("Penalità - Collisioni & Anti-Incastro")]
    [SerializeField, Min(0f)]
    private float obstacleCollisionPenalty = 0.06f;

    [SerializeField, Min(0f)]
    private float obstacleHitCooldown = 0.5f;

    [SerializeField, Min(0f)]
    private float obstacleStayPenalty = 0.005f;

    [SerializeField, Min(0.5f)]
    private float maxObstacleStuckTime = 3.0f;

    [SerializeField, Min(0f)]
    private float obstacleStuckPenalty = 1.0f;

    [SerializeField, Min(0f)]
    private float carCollisionPenalty = 0f;

    [Header("Ricompense e Penalità - Combattimento")]
    [SerializeField, Min(0f)]
    private float damageTakenPenaltyPerHp = 0.015f;

    [SerializeField, Min(0f)]
    private float damageDealtRewardPerHp = 0.04f;

    [SerializeField, Min(0f)]
    private float killReward = 2.5f;

    [SerializeField, Min(0f)]
    private float deathPenalty = 3.0f;

    [SerializeField]
    private bool endEpisodeOnDeathInTraining = true;

    [Header("Stabilità della guida & Drift")]
    [SerializeField, Min(0f)]
    private float throttleChangePenalty = 0.001f;

    [SerializeField, Min(0f)]
    private float directionSwitchPenalty = 0.015f;

    [SerializeField, Range(0f, 1f)]
    private float directionSwitchThreshold = 0.2f;

    [SerializeField, Min(0f)]
    private float driftTogglePenalty = 0.0005f;

    [SerializeField, Min(0f)]
    private float uselessDriftPenalty = 0.0005f;

    [SerializeField, Range(0f, 1f)]
    private float minSteerForUsefulDrift = 0.25f;

    [Header("Controllo avanzamento")]
    [SerializeField, Min(0.1f)]
    private float progressCheckInterval = 1f;

    [SerializeField, Min(0f)]
    private float minimumProgressDistance = 2.5f;

    [SerializeField, Min(0f)]
    private float lowProgressPenalty = 0.06f;

    private Vector3 lastProgressPosition;
    private float nextProgressCheckTime;

    private float lastObstacleHitTime = float.NegativeInfinity;
    private float lastObstacleStayFixedTime = float.NegativeInfinity;
    private float obstacleStuckDuration;

    [Header("Debug guida")]
    [SerializeField] private bool debugDriving = false;

    private float nextDebugTime;

    public override void Initialize()
    {
        car = GetComponent<BumperCarController>();
        health = GetComponent<BumperCarHealth>();
        body = GetComponent<Rigidbody>();

        // Memorizza la posizione iniziale del bot.
        initialPosition = transform.position;
        initialRotation = transform.rotation;

        if (health != null)
        {
            health.OnDamageTaken += HandleDamageTaken;
            health.OnDamageDealt += HandleDamageDealt;
        }

        // La durata degli episodi viene gestita
        // centralmente da ArenaTrainingManager.
        MaxStep = 0;
    }

    private void OnDestroy()
    {
        if (health != null)
        {
            health.OnDamageTaken -= HandleDamageTaken;
            health.OnDamageDealt -= HandleDamageDealt;
        }
    }

    // Chiamato quando inizia un nuovo episodio.
    public override void OnEpisodeBegin()
    {
        lastThrottle = 0f;
        lastSteer = 0f;
        lastDrift = false;

        lastObstacleHitTime = float.NegativeInfinity;
        lastObstacleStayFixedTime = float.NegativeInfinity;
        obstacleStuckDuration = 0f;

        Quaternion spawnRotation = initialRotation;
        if (randomizeSpawnYawInTraining && Academy.Instance.IsCommunicatorOn)
        {
            spawnRotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        }

        car.ResetForEpisode(initialPosition, spawnRotation);

        if (health != null)
        {
            health.ResetForEpisode();
        }

        // Usa initialPosition per evitare di leggere la posizione pre-reset.
        lastProgressPosition = initialPosition;
        nextProgressCheckTime = Time.fixedTime + progressCheckInterval;
    }

    // Raccoglie le informazioni che il bot
    // utilizza per prendere le proprie decisioni.
    public override void CollectObservations(VectorSensor sensor)
    {
        // Velocità rispetto alla direzione dell'automobile.
        Vector3 localVelocity =
            transform.InverseTransformDirection(body.linearVelocity);

        // Velocità angolare rispetto all'automobile.
        Vector3 localAngularVelocity =
            transform.InverseTransformDirection(body.angularVelocity);

        // 1. Velocità laterale.
        sensor.AddObservation(
            Mathf.Clamp(localVelocity.x / referenceSpeed, -1f, 1f));

        // 2. Velocità avanti/indietro.
        sensor.AddObservation(
            Mathf.Clamp(localVelocity.z / referenceSpeed, -1f, 1f));

        // 3. Velocità verticale.
        sensor.AddObservation(
            Mathf.Clamp(localVelocity.y / referenceSpeed, -1f, 1f));

        // 4. Velocità di rotazione orizzontale.
        sensor.AddObservation(
            Mathf.Clamp(localAngularVelocity.y / referenceAngularSpeed, -1f, 1f));

        // 5. Ultima accelerazione richiesta.
        sensor.AddObservation(lastThrottle);

        // 6. Ultima sterzata richiesta.
        sensor.AddObservation(lastSteer);

        // 7. Salute normalizzata [0, 1].
        sensor.AddObservation(health != null ? health.NormalizedHealth : 1f);

        // 8. Stato attuale del drift (0 = normale, 1 = in drift).
        sensor.AddObservation(car.IsDrifting ? 1f : 0f);
    }

    // Riceve le decisioni della rete neurale
    // e le traduce in comandi per l'automobile.
    public override void OnActionReceived(ActionBuffers actions)
    {
        // In partita reale, se il veicolo è distrutto in attesa di respawn, ferma i comandi.
        if (health != null && health.IsDead)
        {
            car.SetInputs(0f, 0f, false);
            return;
        }

        // Legge le due azioni continue (gas, sterzo) e il branch discreto (drift).
        float throttle = Mathf.Clamp(
            actions.ContinuousActions[0], -1f, 1f);

        float steer = Mathf.Clamp(
            actions.ContinuousActions[1], -1f, 1f);

        bool drift =
            actions.DiscreteActions.Length > 0 &&
            actions.DiscreteActions[0] == 1;

        // Valuta stabilità comandi e uso del drift.
        EvaluateDrivingStability(throttle, steer, drift);

        // Valuta movimento e avanzamento.
        EvaluateMovementReward();
        EvaluateProgress();

        // Memorizza gli input per le osservazioni successive.
        lastThrottle = throttle;
        lastSteer = steer;
        lastDrift = drift;

        // Applica i comandi al controller dell'automobile.
        car.SetInputs(throttle, steer, drift);

        if (debugDriving && Time.time >= nextDebugTime)
        {
            nextDebugTime = Time.time + 0.25f;

            float forwardSpeed = Vector3.Dot(
                body.linearVelocity,
                transform.forward
            );

            Debug.Log(
                $"[{name}] Throttle: {throttle:F2} | " +
                $"Steer: {steer:F2} | " +
                $"Drift: {drift} (Active: {car.IsDrifting}) | " +
                $"Velocità: {forwardSpeed:F2} m/s | " +
                $"HP: {(health != null ? health.CurrentHealth : 100f):F0}"
            );
        }
    }

    private void HandleDamageTaken(float damageAmount, bool causedDeath)
    {
        Debug.Log("damaged");
        AddReward(-damageAmount * damageTakenPenaltyPerHp);

        if (causedDeath)
        {
            AddReward(-deathPenalty);

            if (endEpisodeOnDeathInTraining && Academy.Instance.IsCommunicatorOn)
            {
                EndEpisode();
            }
        }
    }

    private void HandleDamageDealt(float damageAmount, bool causedKill)
    {
        AddReward(damageAmount * damageDealtRewardPerHp);

        if (causedKill)
        {
            AddReward(killReward);
        }
    }

    private void EvaluateMovementReward()
    {
        // Calcola la velocità in avanti del veicolo.
        float forwardSpeed = Vector3.Dot(
            body.linearVelocity,
            transform.forward
        );

        if (forwardSpeed > 0f)
        {
            float speedRatio = Mathf.Clamp01(
                forwardSpeed / targetForwardSpeed
            );
            AddReward(movementReward * speedRatio);
        }
        else if (forwardSpeed < -0.5f)
        {
            AddReward(-reversePenalty);
        }

        if (forwardSpeed < stationarySpeedThreshold)
        {
            AddReward(-stationaryPenalty);
        }
    }

    private void EvaluateDrivingStability(float throttle, float steer, bool drift)
    {
        float change = Mathf.Abs(throttle - lastThrottle);
        AddReward(-throttleChangePenalty * change);

        bool reversedDirection =
            Mathf.Abs(throttle) > directionSwitchThreshold &&
            Mathf.Abs(lastThrottle) > directionSwitchThreshold &&
            Mathf.Sign(throttle) != Mathf.Sign(lastThrottle);

        if (reversedDirection)
        {
            AddReward(-directionSwitchPenalty);
        }

        // Scoraggia lo spam del tasto drift on/off ad ogni decisione.
        if (drift != lastDrift)
        {
            AddReward(-driftTogglePenalty);
        }

        // Scoraggia il tenere premuto drift sul dritto o quasi da fermo.
        if (drift && (Mathf.Abs(steer) < minSteerForUsefulDrift || !car.IsDrifting))
        {
            AddReward(-uselessDriftPenalty);
        }
    }

    private void EvaluateProgress()
    {
        if (Time.fixedTime < nextProgressCheckTime)
            return;

        nextProgressCheckTime = Time.fixedTime + progressCheckInterval;

        Vector3 displacement =
            transform.position - lastProgressPosition;

        displacement.y = 0f;

        if (displacement.magnitude < minimumProgressDistance)
        {
            AddReward(-lowProgressPenalty);
        }

        lastProgressPosition = transform.position;
    }

    private void HandleObstacleHit()
    {
        if (Time.fixedTime - lastObstacleHitTime < obstacleHitCooldown)
            return;

        lastObstacleHitTime = Time.fixedTime;
        AddReward(-obstacleCollisionPenalty);
    }

    private void HandleObstacleStay()
    {
        // Evita penalità multiple nello stesso frame fisico se si toccano più collider.
        if (Time.fixedTime <= lastObstacleStayFixedTime)
            return;

        float elapsedSinceLastStay = Time.fixedTime - lastObstacleStayFixedTime;
        if (elapsedSinceLastStay <= Time.fixedDeltaTime * 2.5f)
        {
            obstacleStuckDuration += Time.fixedDeltaTime;
        }
        else
        {
            obstacleStuckDuration = Time.fixedDeltaTime;
        }

        lastObstacleStayFixedTime = Time.fixedTime;
        AddReward(-obstacleStayPenalty);

        // Se il bot rimane incastrato troppo a lungo in training, chiude l'episodio in sicurezza.
        if (obstacleStuckDuration >= maxObstacleStuckTime && Academy.Instance.IsCommunicatorOn)
        {
            obstacleStuckDuration = 0f;
            AddReward(-obstacleStuckPenalty);
            EndEpisode();
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        Collider other = collision.collider;

        if (other.CompareTag("Obstacle"))
        {
            HandleObstacleHit();
        }
        else if (carCollisionPenalty > 0f && other.CompareTag("Car"))
        {
            AddReward(-carCollisionPenalty);
        }
    }

    private void OnCollisionStay(Collision collision)
    {
        if (collision.collider.CompareTag("Obstacle"))
        {
            HandleObstacleStay();
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Obstacle"))
        {
            HandleObstacleHit();
        }
    }

    private void OnTriggerStay(Collider other)
    {
        if (other.CompareTag("Obstacle"))
        {
            HandleObstacleStay();
        }
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var continuous = actionsOut.ContinuousActions;
        var discrete = actionsOut.DiscreteActions;

        continuous[0] = 0f;
        continuous[1] = 0f;

        if (discrete.Length > 0)
            discrete[0] = 0;

        Keyboard keyboard = Keyboard.current;

        if (keyboard == null)
            return;

        bool forward =
            keyboard.wKey.isPressed ||
            keyboard.upArrowKey.isPressed;

        bool backward =
            keyboard.sKey.isPressed ||
            keyboard.downArrowKey.isPressed;

        bool left =
            keyboard.aKey.isPressed ||
            keyboard.leftArrowKey.isPressed;

        bool right =
            keyboard.dKey.isPressed ||
            keyboard.rightArrowKey.isPressed;

        bool drift =
            keyboard.spaceKey.isPressed ||
            keyboard.leftShiftKey.isPressed;

        continuous[0] =
            (forward ? 1f : 0f) -
            (backward ? 1f : 0f);

        continuous[1] =
            (right ? 1f : 0f) -
            (left ? 1f : 0f);

        if (discrete.Length > 0)
            discrete[0] = drift ? 1 : 0;
    }
}