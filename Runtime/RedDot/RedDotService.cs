using System;
using System.Collections.Generic;
using ZeffStudio.Framework.Common;
using ZeffStudio.Framework.Observables;

namespace ZeffStudio.Framework.RedDot
{
    public readonly struct RedDotNodeDebugInfo
    {
        public string Path { get; }
        public int DirectCount { get; }
        public int TotalCount { get; }
        public int ListenerCount { get; }

        public RedDotNodeDebugInfo(string path, int directCount, int totalCount, int listenerCount)
        {
            Path = path;
            DirectCount = directCount;
            TotalCount = totalCount;
            ListenerCount = listenerCount;
        }
    }

    /// <summary>
    /// Hierarchical notification badge tree aggregating leaf counts to ancestor paths in O(depth).
    /// Supports <see cref="LeaseBag"/>-friendly bindings via <see cref="Bind"/> and <see cref="BindFlag"/>
    /// even before child nodes are created.
    /// </summary>
    public sealed class RedDotService : IDisposable
    {
        private const string LogModule = "RedDot";

        private readonly FrameworkLogger _logger;
        private readonly Dictionary<string, Node> _nodes = new Dictionary<string, Node>(StringComparer.Ordinal);
        private bool _isDisposed;

        public int NodeCount => _nodes.Count;
        public bool IsDisposed => _isDisposed;

        public int ActiveBadgeNodeCount
        {
            get
            {
                int active = 0;
                foreach (Node node in _nodes.Values)
                {
                    if (node.TotalCount > 0)
                    {
                        active++;
                    }
                }

                return active;
            }
        }

        public int TotalListenerCount
        {
            get
            {
                int total = 0;
                foreach (Node node in _nodes.Values)
                {
                    if (node.Observable != null)
                    {
                        total += node.Observable.ListenerCount;
                    }
                }

                return total;
            }
        }

        public RedDotService(FrameworkLogger logger = null)
        {
            _logger = logger ?? new FrameworkLogger();
        }

        public void SetCount(string path, int count)
        {
            if (_isDisposed)
            {
                return;
            }

            string normalized = NormalizePath(path);
            Node node = GetOrCreateNode(normalized);
            int clamped = Math.Max(0, count);
            int delta = clamped - node.DirectCount;
            if (delta == 0)
            {
                return;
            }

            node.DirectCount = clamped;
            node.Observable?.SetValue(node.TotalCount);

            Node current = node.Parent;
            while (current != null)
            {
                current.ChildrenCount = Math.Max(0, current.ChildrenCount + delta);
                current.Observable?.SetValue(current.TotalCount);
                current = current.Parent;
            }
        }

        public void SetFlag(string path, bool active)
        {
            SetCount(path, active ? 1 : 0);
        }

        public int Increment(string path, int delta = 1)
        {
            if (_isDisposed)
            {
                return 0;
            }

            string normalized = NormalizePath(path);
            Node node = GetOrCreateNode(normalized);
            int next = Math.Max(0, node.DirectCount + delta);
            SetCount(normalized, next);
            return next;
        }

        public int GetCount(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return 0;
            }

            string normalized = NormalizePath(path);
            return _nodes.TryGetValue(normalized, out Node node) ? node.TotalCount : 0;
        }

        public int GetDirectCount(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return 0;
            }

            string normalized = NormalizePath(path);
            return _nodes.TryGetValue(normalized, out Node node) ? node.DirectCount : 0;
        }

        public bool IsActive(string path) => GetCount(path) > 0;

        public IDisposable Bind(string path, Action<int> onCountChanged, bool invokeImmediately = true)
        {
            if (onCountChanged == null)
            {
                throw new ArgumentNullException(nameof(onCountChanged));
            }

            if (_isDisposed)
            {
                _logger.Warning(LogModule, $"Ignored RedDot.Bind('{path}') because RedDotService is disposed.");
                return BindableSubscription.Empty;
            }

            string normalized = NormalizePath(path);
            Node node = GetOrCreateNode(normalized);
            if (node.Observable == null)
            {
                node.Observable = new BindableProperty<int>(node.TotalCount, logger: _logger);
            }

            return node.Observable.Bind(onCountChanged, invokeImmediately);
        }

        public IDisposable BindFlag(string path, Action<bool> onActiveChanged, bool invokeImmediately = true)
        {
            if (onActiveChanged == null)
            {
                throw new ArgumentNullException(nameof(onActiveChanged));
            }

            if (_isDisposed)
            {
                _logger.Warning(LogModule, $"Ignored RedDot.BindFlag('{path}') because RedDotService is disposed.");
                return BindableSubscription.Empty;
            }

            string normalized = NormalizePath(path);
            Node node = GetOrCreateNode(normalized);
            bool lastState = node.TotalCount > 0;
            bool hasDelivered = !invokeImmediately;

            return Bind(normalized, count =>
            {
                bool active = count > 0;
                if (!hasDelivered)
                {
                    hasDelivered = true;
                    lastState = active;
                    onActiveChanged(active);
                    return;
                }

                if (active != lastState)
                {
                    lastState = active;
                    onActiveChanged(active);
                }
            }, invokeImmediately);
        }

        public void ClearPath(string path)
        {
            if (_isDisposed || string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            string normalized = NormalizePath(path);
            if (!_nodes.TryGetValue(normalized, out Node root))
            {
                return;
            }

            int removedTotal = root.TotalCount;
            if (removedTotal == 0)
            {
                return;
            }

            ClearSubtree(root);

            Node current = root.Parent;
            while (current != null)
            {
                current.ChildrenCount = Math.Max(0, current.ChildrenCount - removedTotal);
                current.Observable?.SetValue(current.TotalCount);
                current = current.Parent;
            }
        }

        public void ClearAll()
        {
            foreach (Node node in _nodes.Values)
            {
                node.DirectCount = 0;
                node.ChildrenCount = 0;
                node.Observable?.SetValue(0);
            }
        }

        public void CopyActiveNodesDebugInfo(List<RedDotNodeDebugInfo> destination)
        {
            if (destination == null)
            {
                return;
            }

            destination.Clear();
            foreach (Node node in _nodes.Values)
            {
                int listeners = node.Observable != null ? node.Observable.ListenerCount : 0;
                if (node.TotalCount > 0 || listeners > 0)
                {
                    destination.Add(new RedDotNodeDebugInfo(node.Path, node.DirectCount, node.TotalCount, listeners));
                }
            }

            destination.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.Ordinal));
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            foreach (Node node in _nodes.Values)
            {
                node.DirectCount = 0;
                node.ChildrenCount = 0;
                node.Observable?.Dispose();
                node.Observable = null;
            }

            _nodes.Clear();
        }

        private Node GetOrCreateNode(string normalizedPath)
        {
            if (_nodes.TryGetValue(normalizedPath, out Node existing))
            {
                return existing;
            }

            string[] segments = normalizedPath.Split('/');
            Node parent = null;
            string currentPath = string.Empty;

            for (int i = 0; i < segments.Length; i++)
            {
                currentPath = i == 0 ? segments[0] : $"{currentPath}/{segments[i]}";
                if (!_nodes.TryGetValue(currentPath, out Node node))
                {
                    node = new Node(currentPath, parent);
                    _nodes.Add(currentPath, node);
                    parent?.Children.Add(node);
                }

                parent = node;
            }

            return parent;
        }

        private static void ClearSubtree(Node root)
        {
            root.DirectCount = 0;
            root.ChildrenCount = 0;
            root.Observable?.SetValue(0);

            for (int i = 0; i < root.Children.Count; i++)
            {
                ClearSubtree(root.Children[i]);
            }
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("RedDot path cannot be null or whitespace.", nameof(path));
            }

            string trimmed = path.Trim().Trim('/');
            if (trimmed.Length == 0)
            {
                throw new ArgumentException("RedDot path cannot consist only of slashes.", nameof(path));
            }

            string[] segments = trimmed.Split('/');
            for (int i = 0; i < segments.Length; i++)
            {
                string seg = segments[i].Trim();
                if (seg.Length == 0)
                {
                    throw new ArgumentException($"RedDot path '{path}' contains an empty segment.", nameof(path));
                }

                segments[i] = seg;
            }

            return string.Join("/", segments);
        }

        private sealed class Node
        {
            public readonly string Path;
            public readonly Node Parent;
            public readonly List<Node> Children = new List<Node>();
            public int DirectCount;
            public int ChildrenCount;
            public BindableProperty<int> Observable;

            public int TotalCount => DirectCount + ChildrenCount;

            public Node(string path, Node parent)
            {
                Path = path;
                Parent = parent;
            }
        }
    }
}
