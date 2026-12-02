using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using Unity.MLAgents.Policies;
using UnityEngine.InputSystem;

[RequireComponent(typeof(BumperCarController))]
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
    private Rigidbody body;

    private Vector3 initialPosition;
    private Quaternion initialRotation;

    private float lastThrottle;
    private float lastSteer;

    [Header("Ricompense - Movimento")]
    [SerializeField, Min(0.1f)]
    private float targetForwardSpeed = 15f;

    [SerializeField, Min(0f)]
    private float movementReward = 0.004f;

    [SerializeField, Min(0f)]
    private float reversePenalty = 0.003f;

    [SerializeField, Min(0f)]
    private float stationarySpeedThreshold = 1.5f;

    [SerializeField, Min(0f)]
    private float stationaryPenalty = 0.002f;

    [Header("Penalità - Collisioni")]
    [SerializeField, Min(0f)]
    private float obstacleCollisionPenalty = 0.06f;

    [SerializeField, Min(0f)]
    private float obstacleStayPenalty = 0.005f;

    [SerializeField, Min(0f)]
    private float carCollisionPenalty = 0.02f;

    [Header("Stabilità della guida")]
    [SerializeField, Min(0f)]
    private float throttleChangePenalty = 0.001f;

    [SerializeField, Min(0f)]
    private float directionSwitchPenalty = 0.015f;

    [SerializeField, Range(0f, 1f)]
    private float directionSwitchThreshold = 0.2f;

    [Header("Controllo avanzamento")]
    [SerializeField, Min(0.1f)]
    private float progressCheckInterval = 1f;

    [SerializeField, Min(0f)]
    private float minimumProgressDistance = 2.0f;

    [SerializeField, Min(0f)]
    private float lowProgressPenalty = 0.05f;

    private Vector3 lastProgressPosition;
    private float nextProgressCheckTime;

    [Header("Debug guida")]
    [SerializeField] private bool debugDriving = false;

    private float nextDebugTime;

    public override void Initialize()
    {
        car = GetComponent<BumperCarController>();
        body = GetComponent<Rigidbody>();

        // Memorizza la posizione iniziale del bot.
        initialPosition = transform.position;
        initialRotation = transform.rotation;

        // La durata degli episodi viene gestita
        // centralmente da ArenaTrainingManager.
        MaxStep = 0;
    }

    // Chiamato quando inizia un nuovo episodio.
    public override void OnEpisodeBegin()
    {
        lastThrottle = 0f;
        lastSteer = 0f;

        car.ResetForEpisode(initialPosition, initialRotation);

        // Ripristina il controllo dell'avanzamento.
        lastProgressPosition = transform.position;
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
    }

    // Riceve le decisioni della rete neurale
    // e le traduce in comandi per l'automobile.
    public override void OnActionReceived(ActionBuffers actions)
    {
        // Legge le due azioni continue della rete neurale.
        float throttle = Mathf.Clamp(
            actions.ContinuousActions[0], -1f, 1f);

        float steer = Mathf.Clamp(
            actions.ContinuousActions[1], -1f, 1f);

        // Valuta i comandi prima di aggiornare
        // i valori della decisione precedente.
        EvaluateDrivingStability(throttle);

        // Valuta movimento e avanzamento.
        EvaluateMovementReward();
        EvaluateProgress();

        // Memorizza gli input per le osservazioni successive.
        lastThrottle = throttle;
        lastSteer = steer;

        // Applica i comandi al controller dell'automobile.
        // Il drift rimane disabilitato nel primo addestramento.
        car.SetInputs(throttle, steer, false);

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
                $"Velocità: {forwardSpeed:F2} m/s"
            );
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
            // Normalizza la velocità tra 0 e 1 e premia il movimento in avanti.
            float speedRatio = Mathf.Clamp01(
                forwardSpeed / targetForwardSpeed
            );
            AddReward(movementReward * speedRatio);
        }
        else if (forwardSpeed < -0.5f)
        {
            // Penalizza la retromarcia per scoraggiare il loop avanti-indietro.
            AddReward(-reversePenalty);
        }

        // Penalizza il veicolo se non avanza abbastanza.
        if (forwardSpeed < stationarySpeedThreshold)
        {
            AddReward(-stationaryPenalty);
        }
    }

    private void EvaluateDrivingStability(float throttle)
    {
        // Quanto è cambiato il comando rispetto
        // alla decisione precedente?
        float change = Mathf.Abs(throttle - lastThrottle);

        // Piccola penalità proporzionale al cambiamento.
        AddReward(-throttleChangePenalty * change);

        // Penalizza un'inversione marcata avanti/retro.
        bool reversedDirection =
            Mathf.Abs(throttle) > directionSwitchThreshold &&
            Mathf.Abs(lastThrottle) > directionSwitchThreshold &&
            Mathf.Sign(throttle) != Mathf.Sign(lastThrottle);

        if (reversedDirection)
        {
            AddReward(-directionSwitchPenalty);
        }
    }

    private void EvaluateProgress()
    {
        if (Time.fixedTime < nextProgressCheckTime)
            return;

        nextProgressCheckTime = Time.fixedTime + progressCheckInterval;

        // Calcola lo spostamento orizzontale
        // rispetto all'ultimo controllo.
        Vector3 displacement =
            transform.position - lastProgressPosition;

        displacement.y = 0f;

        float distance = displacement.magnitude;

        // Penalizza le situazioni in cui il bot
        // rimane praticamente nella stessa zona.
        if (distance < minimumProgressDistance)
        {
            AddReward(-lowProgressPenalty);
        }

        lastProgressPosition = transform.position;
    }

    private void OnCollisionEnter(Collision collision)
    {
        Collider other = collision.collider;

        // Collisione con pareti o ostacoli.
        if (other.CompareTag("Obstacle"))
        {
            AddReward(-obstacleCollisionPenalty);
        }
        // Collisione con altre auto.
        else if (other.CompareTag("Car"))
        {
            AddReward(-carCollisionPenalty);
        }
    }

    private void OnCollisionStay(Collision collision)
    {
        // Penalizza il restare incollati o strisciare contro pareti/ostacoli.
        if (collision.collider.CompareTag("Obstacle"))
        {
            AddReward(-obstacleStayPenalty);
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        // Riconosce anche i sensori laterali delle rampe.
        if (other.CompareTag("Obstacle"))
        {
            AddReward(-obstacleCollisionPenalty);
        }
    }

    private void OnTriggerStay(Collider other)
    {
        // Penalizza il rimanere bloccati dentro i trigger laterali delle rampe.
        if (other.CompareTag("Obstacle"))
        {
            AddReward(-obstacleStayPenalty);
        }
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var actions = actionsOut.ContinuousActions;

        actions[0] = 0f;
        actions[1] = 0f;

        Keyboard keyboard = Keyboard.current;

        if (keyboard == null)
            return;

        // Accelerazione e retromarcia
        bool forward =
            keyboard.wKey.isPressed ||
            keyboard.upArrowKey.isPressed;

        bool backward =
            keyboard.sKey.isPressed ||
            keyboard.downArrowKey.isPressed;

        // Sterzata
        bool left =
            keyboard.aKey.isPressed ||
            keyboard.leftArrowKey.isPressed;

        bool right =
            keyboard.dKey.isPressed ||
            keyboard.rightArrowKey.isPressed;

        // Azione 0: accelerazione [-1, 1]
        actions[0] =
            (forward ? 1f : 0f) -
            (backward ? 1f : 0f);

        // Azione 1: sterzata [-1, 1]
        actions[1] =
            (right ? 1f : 0f) -
            (left ? 1f : 0f);
    }
}