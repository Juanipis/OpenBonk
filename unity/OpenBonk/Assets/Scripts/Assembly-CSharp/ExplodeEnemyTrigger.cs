using UnityEngine;
using Assets.Scripts.Actors;
using Assets.Scripts.Managers;

public class ExplodeEnemyTrigger : MonoBehaviour
{
	public float radius;

	private static readonly Collider[] overlapBuffer = new Collider[64];
	private static int cachedEnemyLayer = -1;

	private void Start()
	{
		if (cachedEnemyLayer < 0) cachedEnemyLayer = LayerMask.NameToLayer("Enemy");
		int count = Physics.OverlapSphereNonAlloc(transform.position, radius, overlapBuffer, GameManager.Instance.whatIsEnemy);
		for (int i = 0; i < count; i++)
		{
			Collider collider = overlapBuffer[i];
			if (collider == null || collider.gameObject.layer != cachedEnemyLayer ||
				!EnemyManager.Instance.GetEnemy(collider, out var enemy)) continue;
			Vector3 delta = collider.transform.position - transform.position;
			float distanceFactor = (delta.magnitude - 1f) / radius;
			var damage = new DamageContainer(0f, "ExplodeEnemyTrigger (Bug probably)");
			damage.direction = delta.normalized + Vector3.up * 0.4f;
			damage.knockback = distanceFactor < 0.3f ? 42f : (1f - Mathf.Min(1f, distanceFactor)) * 60f;
			enemy.enemyMovement.Knockback(damage);
		}
	}
}
