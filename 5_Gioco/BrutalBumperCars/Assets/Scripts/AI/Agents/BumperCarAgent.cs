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
    #region Costanti di Configurazione Training

    // Normalizzazione osservazioni & Radar
    private const float ReferenceSpeed = 24f;
    private const float ReferenceAngularSpeed = 3f;
    private const float RadarReferenceDistance = 60f;

    // Gestione episodi e spawn (Training)
    private const int MaxEpisodeSteps = 1500; // 30s a 50 Hz con Take Actions Between Decisions attivo
    private const bool RandomizeSpawnYawInTraining = true;
    private const bool EndEpisodeOnDeathInTraining = true;

    // Ricompense - Movimento & Inseguimento ad alta velocità
    private const float TargetForwardSpeed = 22f;
    private const float MovementReward = 0.002f;
    private const float PursuitReward = 0.001f;
    private const float MinClosingSpeedForPursuit = 6.0f;
    private const float MinDistanceForPursuit = 5.0f;
    private const float ReversePenalty = 0.004f;
    private const float StationarySpeedThreshold = 6.0f;
    private const float StationaryPenalty = 0.004f;

    // Penalità - Collisioni & Anti-Incastro
    private const float ObstacleCollisionPenalty = 0.06f;
    private const float ObstacleHitCooldown = 0.5f;
    private const float ObstacleStayPenalty = 0.005f;
    private const float MaxObstacleStuckTime = 3.0f;
    private const float ObstacleStuckPenalty = 1.0f;

    // Ricompense e Penalità - Combattimento
    private const float DamageTakenPenaltyPerHp = 0.015f;
    private const float DamageDealtRewardPerHp = 0.06f;
    private const float KillReward = 4.0f;
    private const float DeathPenalty = 3.0f;

    // Stabilità e fluidità della guida
    private const float ThrottleChangePenalty = 0.001f;
    private const float SteerChangePenalty = 0.001f;
    private const float DirectionSwitchPenalty = 0.015f;
    private const float DirectionSwitchThreshold = 0.2f;
    private const float DriftTogglePenalty = 0.001f;

    // Controllo avanzamento
    private const float ProgressCheckInterval = 1.0f;
    private const float MinimumProgressDistance = 4.0f;
    private const float LowProgressPenalty = 0.06f;

    #endregion

    [Header("Debug guida")]
    [SerializeField] private bool debugDriving = false;

    private BumperCarController car;
    private BumperCarHealth health;
    private Rigidbody body;
    private BumperCarHealth[] arenaCars;

    private Vector3 initialPosition;
    private Quaternion initialRotation;

    private float lastThrottle;
    private float lastSteer;
    private bool lastDrift;

    private Vector3 lastProgressPosition;
    private float nextProgressCheckTime;

    private float lastObstacleHitTime = float.NegativeInfinity;
    private float lastObstacleStayFixedTime = float.NegativeInfinity;
    private float obstacleStuckDuration;

    private float nextDebugTime;

    public override void Initialize()
    {
        car = GetComponent<BumperCarController>();
        health = GetComponent<BumperCarHealth>();
        body = GetComponent<Rigidbody>();

        initialPosition = transform.position;
        initialRotation = transform.rotation;

        // In training isola il radar ai soli veicoli figli della stessa Arena.
        if (Academy.Instance.IsCommunicatorOn && transform.parent != null)
        {
            arenaCars = transform.parent.GetComponentsInChildren<BumperCarHealth>(true);
        }

        if (health != null)
        {
            health.OnDamageTaken += HandleDamageTaken;
            health.OnDamageDealt += HandleDamageDealt;
        }

        MaxStep = Academy.Instance.IsCommunicatorOn ? MaxEpisodeSteps : 0;
    }

    private void OnDestroy()
    {
        if (health != null)
        {
            health.OnDamageTaken -= HandleDamageTaken;
            health.OnDamageDealt -= HandleDamageDealt;
        }
    }

    public override void OnEpisodeBegin()
    {
        lastThrottle = 0f;
        lastSteer = 0f;
        lastDrift = false;

        lastObstacleHitTime = float.NegativeInfinity;
        lastObstacleStayFixedTime = float.NegativeInfinity;
        obstacleStuckDuration = 0f;

        Quaternion spawnRotation = initialRotation;
        if (RandomizeSpawnYawInTraining && Academy.Instance.IsCommunicatorOn)
        {
            spawnRotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        }

        car.ResetForEpisode(initialPosition, spawnRotation);

        if (health != null)
        {
            health.ResetForEpisode();
        }

        lastProgressPosition = initialPosition;
        nextProgressCheckTime = Time.fixedTime + ProgressCheckInterval;
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        Vector3 localVelocity =
            transform.InverseTransformDirection(body.linearVelocity);

        Vector3 localAngularVelocity =
            transform.InverseTransformDirection(body.angularVelocity);

        // 1. Velocità laterale.
        sensor.AddObservation(
            Mathf.Clamp(localVelocity.x / ReferenceSpeed, -1f, 1f));

        // 2. Velocità avanti/indietro.
        sensor.AddObservation(
            Mathf.Clamp(localVelocity.z / ReferenceSpeed, -1f, 1f));

        // 3. Velocità verticale.
        sensor.AddObservation(
            Mathf.Clamp(localVelocity.y / ReferenceSpeed, -1f, 1f));

        // 4. Velocità di rotazione orizzontale.
        sensor.AddObservation(
            Mathf.Clamp(localAngularVelocity.y / ReferenceAngularSpeed, -1f, 1f));

        // 5. Ultima accelerazione richiesta.
        sensor.AddObservation(lastThrottle);

        // 6. Ultima sterzata richiesta.
        sensor.AddObservation(lastSteer);

        // 7. Salute normalizzata [0, 1].
        sensor.AddObservation(health != null ? health.NormalizedHealth : 1f);

        // 8. Stato attuale del drift (0 = normale, 1 = in drift).
        sensor.AddObservation(car.IsDrifting ? 1f : 0f);

        // 9-13. Radar sull'avversario vivo più vicino (direzione locale 3D, distanza, HP).
        BumperCarHealth target = FindNearestOpponent();
        if (target != null)
        {
            Vector3 toTarget = target.transform.position - transform.position;
            float distance = toTarget.magnitude;
            Vector3 localDir = distance > 0.001f
                ? transform.InverseTransformDirection(toTarget / distance)
                : Vector3.zero;

            sensor.AddObservation(localDir.x);
            sensor.AddObservation(localDir.y);
            sensor.AddObservation(localDir.z);
            sensor.AddObservation(Mathf.Clamp01(distance / RadarReferenceDistance));
            sensor.AddObservation(target.NormalizedHealth);
        }
        else
        {
            sensor.AddObservation(0f);
            sensor.AddObservation(0f);
            sensor.AddObservation(0f);
            sensor.AddObservation(1f);
            sensor.AddObservation(0f);
        }
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        if (health != null && health.IsDead)
        {
            car.SetInputs(0f, 0f, false);
            return;
        }

        float throttle = Mathf.Clamp(
            actions.ContinuousActions[0], -1f, 1f);

        float steer = Mathf.Clamp(
            actions.ContinuousActions[1], -1f, 1f);

        bool drift =
            actions.DiscreteActions.Length > 0 &&
            actions.DiscreteActions[0] == 1;

        EvaluateDrivingStability(throttle, steer, drift);
        EvaluateMovementReward();
        EvaluatePursuitReward();
        EvaluateProgress();

        lastThrottle = throttle;
        lastSteer = steer;
        lastDrift = drift;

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

    private BumperCarHealth FindNearestOpponent()
    {
        BumperCarHealth nearest = null;
        float bestSqrDist = float.PositiveInfinity;
        Vector3 myPos = transform.position;

        if (arenaCars != null && arenaCars.Length > 1)
        {
            for (int i = 0; i < arenaCars.Length; i++)
            {
                BumperCarHealth candidate = arenaCars[i];
                if (!IsValidOpponent(candidate))
                    continue;

                float sqrDist = (candidate.transform.position - myPos).sqrMagnitude;
                if (sqrDist < bestSqrDist)
                {
                    bestSqrDist = sqrDist;
                    nearest = candidate;
                }
            }

            return nearest;
        }

        var allCars = BumperCarHealth.AllCars;
        for (int i = 0; i < allCars.Count; i++)
        {
            BumperCarHealth candidate = allCars[i];
            if (!IsValidOpponent(candidate))
                continue;

            float sqrDist = (candidate.transform.position - myPos).sqrMagnitude;
            if (sqrDist < bestSqrDist)
            {
                bestSqrDist = sqrDist;
                nearest = candidate;
            }
        }

        return nearest;
    }

    private bool IsValidOpponent(BumperCarHealth candidate)
    {
        return candidate != null &&
               candidate != health &&
               candidate.isActiveAndEnabled &&
               !candidate.IsDead;
    }

    private void HandleDamageTaken(float damageAmount, bool causedDeath)
    {
        AddReward(-damageAmount * DamageTakenPenaltyPerHp);

        if (causedDeath)
        {
            AddReward(-DeathPenalty);

            if (EndEpisodeOnDeathInTraining && Academy.Instance.IsCommunicatorOn)
            {
                EndEpisode();
            }
        }
    }

    private void HandleDamageDealt(float damageAmount, bool causedKill)
    {
        AddReward(damageAmount * DamageDealtRewardPerHp);

        if (causedKill)
        {
            AddReward(KillReward);
        }
    }

    private void EvaluateMovementReward()
    {
        float forwardSpeed = Vector3.Dot(
            body.linearVelocity,
            transform.forward
        );

        if (forwardSpeed > 0f)
        {
            float speedRatio = Mathf.Clamp01(
                forwardSpeed / TargetForwardSpeed
            );
            AddReward(MovementReward * speedRatio);
        }
        else if (forwardSpeed < -0.5f)
        {
            AddReward(-ReversePenalty);
        }

        if (forwardSpeed < StationarySpeedThreshold)
        {
            AddReward(-StationaryPenalty);
        }
    }

    private void EvaluatePursuitReward()
    {
        BumperCarHealth target = FindNearestOpponent();
        if (target == null)
            return;

        Vector3 toTarget = target.transform.position - transform.position;
        float sqrDist = toTarget.sqrMagnitude;
        if (sqrDist < MinDistanceForPursuit * MinDistanceForPursuit)
            return;

        float distance = Mathf.Sqrt(sqrDist);
        Vector3 dirToTarget = toTarget / distance;
        float closingSpeed = Vector3.Dot(body.linearVelocity, dirToTarget);

        if (closingSpeed > MinClosingSpeedForPursuit)
        {
            float pursuitRatio = Mathf.Clamp01(closingSpeed / TargetForwardSpeed);
            AddReward(PursuitReward * pursuitRatio);
        }
    }

    private void EvaluateDrivingStability(float throttle, float steer, bool drift)
    {
        float throttleChange = Mathf.Abs(throttle - lastThrottle);
        AddReward(-ThrottleChangePenalty * throttleChange);

        float steerChange = Mathf.Abs(steer - lastSteer);
        AddReward(-SteerChangePenalty * steerChange);

        bool reversedDirection =
            Mathf.Abs(throttle) > DirectionSwitchThreshold &&
            Mathf.Abs(lastThrottle) > DirectionSwitchThreshold &&
            Mathf.Sign(throttle) != Mathf.Sign(lastThrottle);

        if (reversedDirection)
        {
            AddReward(-DirectionSwitchPenalty);
        }

        if (drift != lastDrift)
        {
            AddReward(-DriftTogglePenalty);
        }
    }

    private void EvaluateProgress()
    {
        if (Time.fixedTime < nextProgressCheckTime)
            return;

        nextProgressCheckTime = Time.fixedTime + ProgressCheckInterval;

        Vector3 displacement =
            transform.position - lastProgressPosition;

        displacement.y = 0f;

        if (displacement.magnitude < MinimumProgressDistance)
        {
            AddReward(-LowProgressPenalty);
        }

        lastProgressPosition = transform.position;
    }

    private void HandleObstacleHit()
    {
        if (Time.fixedTime - lastObstacleHitTime < ObstacleHitCooldown)
            return;

        lastObstacleHitTime = Time.fixedTime;
        AddReward(-ObstacleCollisionPenalty);
    }

    private void HandleObstacleStay()
    {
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
        AddReward(-ObstacleStayPenalty);

        if (obstacleStuckDuration >= MaxObstacleStuckTime && Academy.Instance.IsCommunicatorOn)
        {
            obstacleStuckDuration = 0f;
            AddReward(-ObstacleStuckPenalty);
            EndEpisode();
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (collision.collider.CompareTag("Obstacle"))
        {
            HandleObstacleHit();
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