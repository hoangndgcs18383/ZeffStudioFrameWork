using UnityEngine;
using ZeffStudio.Framework.Pooling;

namespace ZeffStudio.Framework.Samples
{
    /// <summary>
    /// Example pooled component implementing <see cref="IPoolable"/>.
    /// Demonstrates the state reset boundary:
    /// - The pool handles GameObject activation, parenting, and local transform reset.
    /// - This component resets its own gameplay state (velocity, lifetime, fired flag).
    /// </summary>
    public sealed class PooledProjectileExample : MonoBehaviour, IPoolable
    {
        private Vector3 _velocity;
        private float _remainingLifetime;
        private bool _isLaunched;

        public void Launch(Vector3 velocity, float lifetimeSeconds)
        {
            _velocity = velocity;
            _remainingLifetime = lifetimeSeconds;
            _isLaunched = true;
        }

        public void OnRentFromPool()
        {
            // Called after SetActive(true) and after Rent(position, rotation, parent) applies pose.
            _velocity = Vector3.zero;
            _remainingLifetime = 0f;
            _isLaunched = false;
        }

        public void OnReturnToPool()
        {
            // Called right before SetActive(false) — safe to stop coroutines, particles, or trails here.
            _velocity = Vector3.zero;
            _remainingLifetime = 0f;
            _isLaunched = false;
        }

        private void Update()
        {
            if (!_isLaunched)
            {
                return;
            }

            transform.position += _velocity * Time.deltaTime;
            _remainingLifetime -= Time.deltaTime;
        }

        public bool IsExpired => _isLaunched && _remainingLifetime <= 0f;
    }
}
