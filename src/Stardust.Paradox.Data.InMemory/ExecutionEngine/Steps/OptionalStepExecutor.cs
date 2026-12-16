using Stardust.Paradox.Data.Annotations.Annotations;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Stardust.Paradox.Data.InMemory.ExecutionEngine.Steps
{
    /// <summary>
    /// Executes the optional() step which applies a traversal and returns the result,
    /// or the original traverser if the traversal produces no results.
    /// 
    /// TinkerPop Reference: https://tinkerpop.apache.org/docs/current/reference/#optional-step
    /// 
    /// Behavior:
    /// - Applies the inner traversal to each traverser
    /// - If the traversal produces results, returns those results
    /// - If the traversal produces no results, returns the original traverser
    /// 
    /// Example:
    /// g.V('1').optional(out('knows')) - returns neighbors if any, otherwise returns vertex '1'
    /// </summary>
    [UsedImplicitly]
    public class OptionalStepExecutor : StepExecutorBase
    {
        public OptionalStepExecutor(Core.InMemoryGraphDatabase database) : base(database)
        {
        }

        public override string StepName => "optional";

        public override string StepDescription =>
            "Applies a traversal and returns its result. If the traversal returns no results, " +
            "returns the original traverser. This allows for optional traversal paths. " +
            "Example: g.V('1').optional(out('knows')) returns neighbors if any, otherwise vertex '1'.";

        public override void Execute(TinkerGraphStep step, TinkerTraversalContext context)
        {
            if (step.NestedTraversal == null || step.NestedTraversal.Count == 0)
                throw new ArgumentException("optional requires a non-empty child traversal.", nameof(step));

            var newTraversers = new List<Traverser>();
            var executor = new TinkerGraphQueryExecutor(Database);
            foreach (var traverser in context.Traversers)
            {
                var nestedContext = context.Clone();
                nestedContext.Traversers = new List<Traverser> { traverser.Split() };
                for (var i = 0; i < step.NestedTraversal.Count; i++)
                {
                    nestedContext.SetMetadata("current_step_index", i);
                    nestedContext.SetMetadata("all_steps", step.NestedTraversal);
                    executor.ExecuteStep(step.NestedTraversal[i], nestedContext);
                }

                if (nestedContext.Traversers.Any())
                    newTraversers.AddRange(nestedContext.Traversers);
                else
                    newTraversers.Add(traverser);
            }

            context.Traversers = newTraversers;
        }
    }
}
