using UnityEngine;

public class FollowPlayer : MonoBehaviour
{
    public Transform player;
    // Set offset in Inspector, e.g., (X: 0, Y: 3, Z: -5) to sit behind and slightly above the player
    public Vector3 offset = new Vector3(0f, 3f, -5f); 
    public float smoothSpeed = 10f;
    
    private Vector3 TargetPosition => player.position + player.rotation * offset;

    void OnEnable()
    {
        if (player == null) return;
        transform.position = TargetPosition;
        transform.LookAt(player.position + Vector3.up * 1.5f);
    }

    void LateUpdate()
    {
        if (player == null) return;

        // Smoothly move camera toward target position
        transform.position = Vector3.Lerp(transform.position, TargetPosition, smoothSpeed * Time.deltaTime);

        // Keep looking at the player (slightly above their pivot for a better view angle)
        Vector3 lookAtTarget = player.position + Vector3.up * 1.5f;
        transform.LookAt(lookAtTarget);
    }
}