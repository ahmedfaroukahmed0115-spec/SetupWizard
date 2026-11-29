using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SetupWizard.Services
{
    public class RollbackSummary
    {
        public int TotalActions { get; set; }
        public int Succeeded { get; set; }
        public int Failed { get; set; }
        public bool HasActions => TotalActions > 0;
    }

    /// <summary>
    /// Tracks reversible deployment steps in LIFO (reverse) order and executes them automatically
    /// if an installation or update fails or is cancelled.
    /// </summary>
    public class RollbackManager
    {
        private readonly Stack<(string Description, Func<Action<string>, Task> Action)> _actions =
            new Stack<(string, Func<Action<string>, Task>)>();

        public int PendingCount => _actions.Count;

        public void Register(string description, Func<Action<string>, Task> undoAction)
        {
            if (undoAction == null)
                return;

            _actions.Push((description ?? "Undo step", undoAction));
        }

        public void Clear()
        {
            _actions.Clear();
        }

        /// <summary>
        /// Executes all registered rollback actions in reverse order.
        /// Individual rollback failures are logged as warnings so remaining cleanup actions still execute.
        /// </summary>
        public async Task<RollbackSummary> ExecuteRollbackAsync(Action<string> log)
        {
            var summary = new RollbackSummary { TotalActions = _actions.Count };
            if (_actions.Count == 0)
            {
                log?.Invoke("No rollback actions registered.");
                return summary;
            }

            log?.Invoke($"=== STARTING AUTOMATIC ROLLBACK ({_actions.Count} action(s)) ===");

            while (_actions.Count > 0)
            {
                var (description, action) = _actions.Pop();
                try
                {
                    log?.Invoke($"[ROLLBACK] {description}...");
                    await action(log).ConfigureAwait(false);
                    summary.Succeeded++;
                }
                catch (Exception ex)
                {
                    summary.Failed++;
                    log?.Invoke($"[ROLLBACK WARN] '{description}' encountered an error: {ex.Message}");
                }
            }

            log?.Invoke($"=== ROLLBACK COMPLETED ({summary.Succeeded} succeeded, {summary.Failed} warning(s)) ===");
            return summary;
        }
    }
}
