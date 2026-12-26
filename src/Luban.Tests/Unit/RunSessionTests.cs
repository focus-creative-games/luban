// Copyright 2025 Code Philosophy
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using System.Text.Json;
using System.Text.Json.Nodes;
using Luban.CodeTarget;
using Luban.CSharp.TypeVisitors;
using Luban.CustomBehaviour;
using Luban.Defs;
using Luban.Diagnostics;
using Luban.Inspection;
using Luban.Pipeline;
using Luban.RawDefs;
using Luban.Tests.Helpers;
using Luban.Types;
using Xunit;

namespace Luban.Tests;

public class RunSessionTests
{
    [Fact]
    public void OnlyBuiltInAssembliesContributeBehaviours()
    {
        var session = RunSession.Create(new());
        Assert.False(session.Validators.TryCreateDataValidator("session-probe", "", out _));
        Assert.True(session.Validators.TryCreateDataValidator("range", "", out _));
        Assert.NotNull(session.DataLoaders.CreateDataLoader("xlsx"));
        Assert.NotNull(session.Pipelines.CreatePipeline("default", session));
        Assert.False(session.CreateChild().Validators.TryCreateDataValidator("session-probe", "", out _));
    }

    [Fact]
    public void CompilationKeepsTargetsAndVariantsStableAcrossForks()
    {
        var session = RunSession.Create(new());
        var raw = new RawAssembly { Targets = new() { new RawTarget { Name = "server" } } };
        var variants = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["mode"] = "base" };
        var assembly = new DefAssembly(raw, "server", null, null, variants, session.Validators);
        Assert.Single(raw.Targets);
        raw.Targets.Clear();
        variants["mode"] = "other";
        var candidate = assembly.Fork(session.CreateChild().Validators);
        foreach (var compiled in new[] { assembly, candidate })
        {
            Assert.Same(compiled.Target, Assert.Single(compiled.Targets));
            Assert.True(compiled.TryGetVariantName("MODE", out string mode));
            Assert.Equal("base", mode);
        }
    }

    [Fact]
    public void CandidateOwnsConfigurationTagsAndServices()
    {
        InspectionTestSupport.WithData("validators/range/pass", (session, data, args, snapshot) =>
        {
            data.Config.Profiles["test"] = new() { IncludeTags = new() { "base" } };
            var child = session.CreateChild();
            args.Config = child.Config;
            var candidate = Schema.SchemaCompilation.Compile(args, child);
            Assert.Same(child.GenerationContext, candidate);
            Assert.Same(child.Env, candidate.Options);
            Assert.NotSame(data.Options, candidate.Options);
            candidate.Config.Profiles["test"].IncludeTags.Clear();
            candidate.Config.Targets.First().Groups.Clear();
            candidate.IncludeTags.Add("changed");
            Assert.Single(data.Config.Profiles["test"].IncludeTags);
            Assert.NotEmpty(data.Config.Targets.First().Groups);
            Assert.Empty(data.IncludeTags);
        });
    }

    [Fact]
    public void FailedInitializationDoesNotPublishPartialData()
    {
        InspectionTestSupport.WithData("validators/range/pass", (session, data, args, snapshot) =>
        {
            args.IncludeTags.Add("include");
            args.ExcludeTags.Add("exclude");
            Assert.Throws<LubanException>(() => Schema.SchemaCompilation.Compile(args, session));
            Assert.Null(session.GenerationContext);
            Assert.Empty(data.IncludeTags);
        });
    }

    [Fact]
    public void ReportsDoNotShareLiveCountersOrDiagnosticLocations()
    {
        var validation = new ValidationSession(new EnvManager(new()));
        validation.Scope.LoadedTables.AddRange(["Z", "A"]);
        var item = new DiagnosticItem
        {
            Source = new() { File = "original" },
            Args = ["first"],
        };
        validation.Add(item);
        item.Source.File = "changed";
        var report = validation.Report();
        validation.RecordValidated(false);
        Assert.Equal(0, report.Validation.Scope.ValidatedRecords);
        Assert.Equal(["A", "Z"], report.Validation.Scope.LoadedTables);
        Assert.Equal(["Z", "A"], validation.Scope.LoadedTables);
        Assert.Equal("original", report.Errors.Single().Source.File);
        report.Errors.Single().Args.Clear();
        Assert.Single(validation.Report().Errors.Single().Args);
    }

    [Fact]
    public async Task ParallelReportsUseTheSessionLanguageIncludingChildSessions()
    {
        var error = new AggregateException(new LubanException("error.cli.validation_fail"));
        var en = RunSession.Create(new(), new MessageCatalog("en-US"));
        var zh = RunSession.Create(new(), new MessageCatalog("zh-CN"));
        await Task.WhenAll(
            new[] { en, zh }.Select(session =>
                Task.Run(() =>
                {
                    var child = session.CreateChild();
                    Assert.Same(session.Validation.Messages, child.Validation.Messages);
                    var report = child.Validation.Report(error);
                    Assert.Equal(
                        session.Validation.Messages.Format("error.cli.validation_fail"),
                        report.Errors.Single().Message
                    );
                })
            )
        );
        Assert.NotEqual(
            en.Validation.Report(error).Errors.Single().Message,
            zh.Validation.Report(error).Errors.Single().Message
        );
    }

    [Fact]
    public void InspectionCapturesScopeAndProtectsSharedJsonDefaults()
    {
        InspectionTestSupport.WithData("validators/range/pass", (session, data, args, snapshot) =>
        {
            long count = snapshot.Scope.ValidatedRecords;
            session.Validation.RecordValidated(false);
            Assert.Equal(count, snapshot.Scope.ValidatedRecords);
            Assert.True(DataInspection.JsonOptions.IsReadOnly);
            Assert.False(new JsonSerializerOptions(DataInspection.JsonOptions).IsReadOnly);
        });
    }

    [Fact]
    public void StringCacheAppliesOnlyToTheRequestedRead()
    {
        var buffer = new Serialization.ByteBuf();
        buffer.WriteString("first");
        buffer.WriteString("second");
        Assert.Equal("cached", buffer.ReadString(bytes => "cached"));
        Assert.Equal("second", buffer.ReadString());
    }

    [Fact]
    public void ChildTemplateOverrideInvalidatesOnlyItsOwnCachedSourceAndSyntax()
    {
        using var workspace = new TempWorkspace();
        var parent = RunSession.Create(new());
        var overrides = Directory.CreateDirectory(Path.Combine(workspace.Root, "override"));
        File.WriteAllText(Path.Combine(workspace.Root, "probe.sbn"), "base");
        File.WriteAllText(Path.Combine(overrides.FullName, "probe.sbn"), "child");
        parent.Templates.AddTemplateSearchPath(workspace.Root, addFirst: true);
        Assert.Equal("base", parent.Templates.GetTemplate("probe").Render());
        var child = parent.CreateChild();
        child.Templates.AddTemplateSearchPath(overrides.FullName, addFirst: true);
        Assert.Equal("child", child.Templates.GetTemplateString("probe"));
        Assert.Equal("child", child.Templates.GetTemplate("probe").Render());
        Assert.Equal("base", parent.Templates.GetTemplate("probe").Render());
    }

    [Fact]
    public void OptionsAreCopiedAtTheExecutionBoundary()
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["value"] = "original" };
        var options = new EnvManager(values);
        values["value"] = "changed";
        Assert.Equal("original", options.GetOptionRaw("value"));
        Assert.Equal("original", options.SnapshotOptions()["VALUE"]);
        options.SnapshotOptions()["value"] = "other";
        Assert.Equal("original", options.GetOptionRaw("value"));
    }

    [Fact]
    public void GenerationContextConstructionDoesNotRegisterItself()
    {
        var session = RunSession.Create(new());
        var context = new GenerationContext(
            new(),
            session.Env,
            session.Validation,
            session.DataLoaders,
            session.L10N,
            session.SourceFiles
        );
        Assert.Null(session.GenerationContext);
        Assert.Same(session.Validation, context.Validation);
    }

    [Fact]
    public async Task ConcurrentSessionsKeepIndependentValidationAndOptions()
    {
        var sessions = Enumerable.Range(0, 8).Select(i => RunSession.Create(new() { ["id"] = i.ToString() })).ToArray();
        await Task.WhenAll(
            sessions.Select(
                (session, index) =>
                    Task.Run(async () =>
                    {
                        for (int i = 0; i <= index; i++)
                        {
                            await Task.Yield();
                            session.Validation.RecordValidated(false);
                        }
                        Assert.Equal(index.ToString(), session.Env.GetOptionRaw("id"));
                    })
            )
        );
        for (int i = 0; i < sessions.Length; i++)
        {
            Assert.Equal(i + 1, sessions[i].Validation.Scope.ValidatedRecords);
        }
    }

    [Fact]
    public void ChildSessionsHaveIndependentDiagnosticsAndSourceOverlays()
    {
        var parent = RunSession.Create(new());
        parent.SourceFiles.Enabled = true;
        parent.SourceFiles.Overlay["source"] = [1, 2];
        parent.Validation.RecordValidated(false);
        var child = parent.CreateChild();
        child.Validation.RecordValidated(true);
        child.SourceFiles.Overlay["source"][0] = 9;
        child.SourceFiles.Overlay["new"] = [3];
        Assert.Equal(1, parent.Validation.Scope.ValidatedRecords);
        Assert.Equal(0, parent.Validation.Scope.UncheckedRecords);
        Assert.Equal(0, child.Validation.Scope.ValidatedRecords);
        Assert.Equal(1, parent.SourceFiles.Overlay["source"][0]);
        Assert.False(parent.SourceFiles.Overlay.ContainsKey("new"));
        Assert.NotSame(parent.DataLoaders, child.DataLoaders);
        Assert.NotSame(parent.CustomBehaviour, child.CustomBehaviour);
    }

    [Fact]
    public void BehavioursReceiveOnlyTheirDeclaredConstructorDependencies()
    {
        var env = new EnvManager(new() { ["key"] = "value" });
        var validation = new ValidationSession(env);
        var behaviour = (InjectedBehaviour)BehaviourActivator.Create(typeof(InjectedBehaviour), validation, env);
        Assert.Same(env, behaviour.Options);
        Assert.Same(validation, behaviour.Validation);
        Assert.IsType<ParameterlessBehaviour>(BehaviourActivator.Create(typeof(ParameterlessBehaviour), env));
        Assert.Throws<InvalidOperationException>(() => BehaviourActivator.Create(typeof(InjectedBehaviour), env));
        Assert.Throws<InvalidOperationException>(() =>
            BehaviourActivator.Create(typeof(AmbiguousBehaviour), env, validation)
        );
        Assert.Throws<ArgumentException>(() => BehaviourActivator.Create(typeof(ThrowingBehaviour)));
    }

    [Fact]
    public async Task TypeMappersAreBoundToEachCodeTargetAcrossAwaits()
    {
        Task work = null;
        InspectionTestSupport.WithData("validators/range/pass", (session, data, args, snapshot) =>
        {
            var bean = new DefBean(
                new RawBean
                {
                    Name = "Mapped",
                    Namespace = "",
                    Fields = new(),
                    TypeMappers = new()
                    {
                        new()
                        {
                            Targets = new() { "server" },
                            CodeTargets = new() { "first" },
                            Options = new() { ["type"] = "FirstType" },
                        },
                        new()
                        {
                            Targets = new() { "server" },
                            CodeTargets = new() { "second" },
                            Options = new() { ["type"] = "SecondType" },
                        },
                    },
                }
            )
            {
                Assembly = data.Assembly,
            };
            var type = TBean.Create(false, bean, null);
            work = Task.WhenAll(
                new[] { ("first", "FirstType"), ("second", "SecondType") }.Select(pair =>
                    Task.Run(async () =>
                    {
                        var context = new CodeTargetContext(
                            pair.Item1,
                            data,
                            session.Env,
                            session.CodeFormat,
                            session.Templates
                        );
                        var visitor = new UnderlyingDeclaringTypeNameVisitor(context);
                        for (int i = 0; i < 20; i++)
                        {
                            await Task.Yield();
                            Assert.Equal(pair.Item2, type.Apply(visitor));
                        }
                    })
                )
            );
        });
        await work;
    }

    [Fact]
    public async Task ParallelPreviewsPreserveOriginalDataAndReports()
    {
        Task work = null;
        InspectionTestSupport.WithData("validators/range/pass", (session, data, args, baseline) =>
        {
            string originalData = JsonSerializer.Serialize(DataInspection.Capture(data), DataInspection.JsonOptions);
            string originalReport = JsonSerializer.Serialize(session.Validation.Report());
            var originalValidation = session.Validation;
            work = Task.WhenAll(
                    new[] { 20, 999 }.Select(hp =>
                        Task.Run(() =>
                        {
                            var preview = ChangePreview.Run(
                                session,
                                data,
                                args,
                                baseline,
                                session.Validation.Report().Validation,
                                new[]
                                {
                                    new ProposedChange
                                    {
                                        Table = "TbRow",
                                        Key = JsonValue.Create(1),
                                        Path = "/hp",
                                        Value = JsonValue.Create(hp),
                                    },
                                }
                            );
                            Assert.Equal(hp == 20, preview.Report.Ok);
                            Assert.Equal(hp, Assert.Single(preview.Result.Diff.Changes).After.GetValue<int>());
                        })
                    )
                )
                .ContinueWith(
                    task =>
                    {
                        task.GetAwaiter().GetResult();
                        Assert.Same(originalValidation, session.Validation);
                        Assert.Equal(originalReport, JsonSerializer.Serialize(session.Validation.Report()));
                        Assert.Equal(
                            originalData,
                            JsonSerializer.Serialize(DataInspection.Capture(data), DataInspection.JsonOptions)
                        );
                        Assert.Empty(session.SourceFiles.Overlay);
                    },
                    TaskScheduler.Default
                );
        });
        await work;
    }

    [Fact]
    public async Task RealConcurrentRunsKeepTheirOwnValidationEvidence()
    {
        await Task.WhenAll(
            Enumerable
                .Range(0, 6)
                .Select(index =>
                    Task.Run(() =>
                    {
                        bool shouldPass = index % 2 == 0;
                        InspectionTestSupport.WithData(
                            "validators/range/" + (shouldPass ? "pass" : "fail"),
                            (session, data, args, baseline) =>
                            {
                                var report = session.Validation.Report();
                                Assert.Equal(shouldPass, report.Ok);
                                Assert.Equal(!shouldPass, data.AnyValidatorFail);
                                Assert.All(report.Errors, error => Assert.Equal("TbRow", error.Table));
                            }
                        );
                    })
                )
        );
    }

    [Fact]
    public void RulePositionsAreStableWhenOtherRecordsAreVisited()
    {
        InspectionTestSupport.WithData("validators/range/pass", (session, data, args, snapshot) =>
        {
            var table = data.Tables.Single();
            var record = data.GetTableAllDataList(table).Single();
            var first = new Validator.DataValidatorContext(
                data,
                new Validator.RecordValidationContext(table, record, "hp", "TbRow[1].hp", false)
            );
            var second = first.ForRecord(
                new Validator.RecordValidationContext(table, record, "id", "TbRow[1].id", true)
            );
            Assert.Equal("hp", first.Position.FieldPath);
            Assert.False(first.Position.IsUnchecked);
            Assert.Equal("id", second.Position.FieldPath);
            Assert.True(second.Position.IsUnchecked);
            Assert.Same(first.Data, second.Data);
        });
    }

    [Fact]
    public void PreviewRebindsConstructorInjectedValidatorSessions()
    {
        using var workspace = new TempWorkspace();
        string fixture = TestPaths.Fixture("validators/range/pass");
        Directory.CreateDirectory(Path.Combine(workspace.Root, "Defines"));
        Directory.CreateDirectory(Path.Combine(workspace.Root, "Data"));
        File.Copy(Path.Combine(fixture, "luban.conf"), Path.Combine(workspace.Root, "luban.conf"));
        File.Copy(Path.Combine(fixture, "Data", "row.json"), Path.Combine(workspace.Root, "Data", "row.json"));
        string schema = File.ReadAllText(Path.Combine(fixture, "Defines", "schema.xml"));
        File.WriteAllText(
            Path.Combine(workspace.Root, "Defines", "schema.xml"),
            schema.Replace("range=[1,100]", "session-probe=1")
        );
        var config = new GlobalConfigLoader().Load(Path.Combine(workspace.Root, "luban.conf"));
        var session = RunSession.Create(new());
        session.CustomBehaviour.RegisterBehaviour(
            typeof(Validator.ValidatorAttribute),
            "session-probe",
            0,
            dependencies => BehaviourActivator.Create(typeof(SessionProbeValidator), dependencies)
        );
        var args = new PipelineArguments
        {
            Config = config,
            Target = "server",
            SchemaCollector = "default",
            OutputTables = new(),
            IncludeTags = new(),
            ExcludeTags = new(),
        };
        session.Validation.Start(args);
        var data = Schema.SchemaCompilation.Compile(args, session);
        session.Validation.SchemaReady(data);
        data.LoadDatas();
        new Validator.DataValidatorContext(data).ValidateTables(data.Tables);
        session.Validation.Complete();
        string before = JsonSerializer.Serialize(session.Validation.Report());
        var baseline = DataInspection.Capture(data, session.Validation.Scope);
        var preview = ChangePreview.Run(
            session,
            data,
            args,
            baseline,
            session.Validation.Report().Validation,
            new[]
            {
                new ProposedChange
                {
                    Table = "TbRow",
                    Key = JsonValue.Create(1),
                    Path = "/hp",
                    Value = JsonValue.Create(20),
                },
            }
        );
        Assert.False(preview.Report.Ok);
        Assert.Contains(preview.Report.Errors, error => error.Code == "test.session_probe");
        Assert.Equal(before, JsonSerializer.Serialize(session.Validation.Report()));
    }

    [Validator.Validator("session-probe")]
    public sealed class SessionProbeValidator : Validator.DataValidatorBase
    {
        private readonly ValidationSession _validation;

        public SessionProbeValidator(ValidationSession validation) => _validation = validation;

        public override void Compile(DefField field, TType type) { }

        public override void Validate(Validator.DataValidatorContext context, TType type, Datas.DType value) =>
            _validation.Add(
                new DiagnosticItem
                {
                    Category = "validation",
                    Rule = "session-probe",
                    Code = "test.session_probe",
                    Message = "Bound to this execution",
                }
            );
    }

    public sealed class InjectedBehaviour
    {
        public EnvManager Options { get; }
        public ValidationSession Validation { get; }

        public InjectedBehaviour(EnvManager options, ValidationSession validation)
        {
            Options = options;
            Validation = validation;
        }
    }

    public sealed class ParameterlessBehaviour { }

    public sealed class AmbiguousBehaviour
    {
        public AmbiguousBehaviour(EnvManager options) { }

        public AmbiguousBehaviour(ValidationSession validation) { }
    }

    public sealed class ThrowingBehaviour
    {
        public ThrowingBehaviour() => throw new ArgumentException("behaviour failed");
    }
}
