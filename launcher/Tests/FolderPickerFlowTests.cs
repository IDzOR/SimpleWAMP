using System;
using System.Collections.Generic;
using SimpleWamp.Core;
using Xunit;

namespace SimpleWamp.Tests
{
    public class FolderPickerFlowTests
    {
        [Theory]
        [InlineData("", false, "selected", false, "create,configure,initial,show,read,dispose")]
        [InlineData("initial", false, "selected", false, "create,configure,initial,log,show,read,dispose")]
        [InlineData("initial", true, null, false, "create,configure,initial,log,show,dispose")]
        [InlineData("", true, null, false, "create,configure,initial,show,dispose")]
        [InlineData("create", false, "legacy", true, "create,log,legacy")]
        [InlineData("show", false, "legacy", true, "create,configure,initial,show,log,dispose,legacy")]
        [InlineData("read", false, "", false, "create,configure,initial,show,read,log,dispose")]
        [InlineData("configure", false, "", false, "create,configure,log,dispose")]
        public void OnlyActivationOrShowFailureOpensLegacyDialog(string failingStep, bool cancel,
            string expectedSelection, bool expectsLegacy, string trace)
        {
            var calls = new List<string>();
            void Step(string name)
            {
                calls.Add(name);
                if (failingStep == name) throw new InvalidOperationException(name);
            }

            var selection = FolderPickerFlow.Pick(
                () => { Step("create"); return new Session(Step, cancel); },
                () => { Step("legacy"); return "legacy"; },
                (_, __) => Step("log"));

            Assert.Equal(expectedSelection, selection);
            Assert.Equal(trace.Split(','), calls);
            Assert.Equal(expectsLegacy, calls.Contains("legacy"));
            if (expectedSelection == string.Empty)
            {
                Assert.False(Configuration.TryStoreExistingRoot(@"C:\SimpleWAMP", selection, out _, out var validation));
                Assert.Equal(WebRootValidationError.Empty, validation.Error);
            }
        }

        private sealed class Session : IFolderPickSession
        {
            private readonly Action<string> step;
            private readonly bool cancel;

            internal Session(Action<string> step, bool cancel)
            {
                this.step = step;
                this.cancel = cancel;
            }

            public void Configure() => step("configure");
            public void SetInitialFolder() => step("initial");
            public bool Show() { step("show"); return !cancel; }
            public string ReadSelection() { step("read"); return "selected"; }
            public void Dispose() => step("dispose");
        }
    }
}
