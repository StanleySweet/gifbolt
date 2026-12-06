// SPDX-License-Identifier: MIT
using Reqnroll;
using Xunit;

namespace GifBolt.Specs
{
    [Binding]
    public sealed class BehaviorSteps
    {
        private readonly ScenarioContext _ctx;
        private string? _resolved;

        public BehaviorSteps(ScenarioContext ctx) => this._ctx = ctx;

        [When("I resolve the source \"(.*)\"")]
        public void Resolve(string source) => this._resolved = GifBehavior.ResolveFilePath(source);

        [Then("the resolved source is \"(.*)\"")]
        public void Is(string expected) => Assert.Equal(expected, this._resolved);

        [Then("nothing is resolved")]
        public void None() => Assert.Null(this._resolved);

        [When("I apply the loaded settings \"(.*)\" (with|without) autostart")]
        public void Apply(string repeat, string mode)
        {
            var controller = this._ctx.ScenarioContainer.Resolve<ControllerSteps>().Controller;
            GifBehavior.ApplyLoaded(controller, repeat, ScalingFilter.Bilinear, mode == "with");
        }
    }
}
