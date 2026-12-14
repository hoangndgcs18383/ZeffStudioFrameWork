using System;
using UnityEngine;
using ZeffStudio.Framework.Common;

namespace ZeffStudio.Framework.Pooling
{
    /// <summary>
    /// Automatically returns a pooled VFX/effect GameObject back to its pool after an optional
    /// lifetime duration and/or once all attached <see cref="ParticleSystem"/>s finish playing.
    /// </summary>
    public sealed class PooledVfxAutoReturn : MonoBehaviour, IPoolable
    {
        [Tooltip("If > 0, returns automatically after this many seconds regardless of particle state.")]
        [Min(0f)] [SerializeField] private float lifetimeSeconds;

        [Tooltip("Return automatically once all child ParticleSystems stop emitting/staying alive.")]
        [SerializeField] private bool waitForParticleSystems = true;

        [SerializeField] private bool useUnscaledTime;

        private ParticleSystem[] _particleSystems;
        private Action _returnCallback;
        private float _elapsed;
        private bool _hasSeenAliveParticles;
        private bool _hasReturned;

        public void BindReturnAction(Action returnCallback)
        {
            _returnCallback = returnCallback;
            _hasReturned = false;
        }

        public void OnRentFromPool()
        {
            _elapsed = 0f;
            _hasReturned = false;
            _hasSeenAliveParticles = false;

            EnsureParticlesCached();
            for (int i = 0; i < _particleSystems.Length; i++)
            {
                ParticleSystem ps = _particleSystems[i];
                if (ps != null)
                {
                    ps.Clear(withChildren: true);
                    ps.Play(withChildren: true);
                }
            }
        }

        public void OnReturnToPool()
        {
            _hasReturned = true;
            _returnCallback = null;
            _elapsed = 0f;
            _hasSeenAliveParticles = false;

            EnsureParticlesCached();
            for (int i = 0; i < _particleSystems.Length; i++)
            {
                ParticleSystem ps = _particleSystems[i];
                if (ps != null)
                {
                    ps.Stop(withChildren: true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
            }
        }

        public void ReturnNow()
        {
            if (_hasReturned)
            {
                return;
            }

            _hasReturned = true;
            Action callback = _returnCallback;
            _returnCallback = null;
            callback?.Invoke();
        }

        private void Awake()
        {
            EnsureParticlesCached();
        }

        private void Update()
        {
            if (_hasReturned || _returnCallback == null)
            {
                return;
            }

            float dt = useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
            _elapsed += dt;

            if (lifetimeSeconds > 0f && _elapsed >= lifetimeSeconds)
            {
                ReturnNow();
                return;
            }

            if (waitForParticleSystems && _particleSystems != null && _particleSystems.Length > 0)
            {
                bool anyAlive = false;
                for (int i = 0; i < _particleSystems.Length; i++)
                {
                    ParticleSystem ps = _particleSystems[i];
                    if (ps != null && ps.IsAlive(withChildren: true))
                    {
                        anyAlive = true;
                        break;
                    }
                }

                if (anyAlive)
                {
                    _hasSeenAliveParticles = true;
                }
                else if (_hasSeenAliveParticles || _elapsed > 0.1f)
                {
                    ReturnNow();
                }
            }
        }

        private void EnsureParticlesCached()
        {
            if (_particleSystems == null)
            {
                _particleSystems = GetComponentsInChildren<ParticleSystem>(includeInactive: true);
            }
        }
    }
}
