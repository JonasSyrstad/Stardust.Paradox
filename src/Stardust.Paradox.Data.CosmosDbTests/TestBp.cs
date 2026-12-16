using System;
using Stardust.Core;
using Stardust.Nucleus;
using Stardust.Paradox.Data;
using Stardust.Paradox.Data.Traversals;
using Stardust.Particles;

namespace Stardust.Paradox.CosmosDbTest
{
    public class TestBp : IBlueprint
    {
        public void Bind(IConfigurator configuration)
        {
            configuration.AddEntityBinding((type, implementation) =>
            {
                configuration.Bind(type).To(implementation).SetTransientScope();
            })
                .Bind<IGremlinLanguageConnector>()
                .ToConstructor(s => CosmosTestSettings.Current.CreateConnector());
            GremlinFactory.SetActivatorFactory(() => CosmosTestSettings.Current.CreateConnector());
        }

        public Type LoggingType => typeof(LoggingDefaultImplementation);
    }
}
