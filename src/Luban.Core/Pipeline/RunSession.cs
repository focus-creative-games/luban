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

using System.Reflection;
using Luban.CodeFormat;
using Luban.CodeTarget;
using Luban.CustomBehaviour;
using Luban.DataLoader;
using Luban.DataTarget;
using Luban.Diagnostics;
using Luban.L10N;
using Luban.OutputSaver;
using Luban.PostProcess;
using Luban.Schema;
using Luban.Tmpl;
using Luban.Validator;

namespace Luban.Pipeline;

/// <summary>Explicit services and state owned by one execution. No ambient current session.</summary>
public sealed class RunSession
{
    public EnvManager Env { get; }

    public GenerationContext GenerationContext { get; internal set; }

    public LubanConfig Config { get; set; }

    public IPipeline Pipeline { get; set; }

    public ValidationSession Validation { get; }
    public Luban.Inspection.TextSourceFiles SourceFiles { get; }

    public CustomBehaviourManager CustomBehaviour { get; }

    public TemplateManager Templates { get; }

    public SchemaManager Schema { get; }

    public CodeFormatManager CodeFormat { get; }

    public CodeTargetManager CodeTargets { get; }

    public DataTargetManager DataTargets { get; }

    public DataLoaderManager DataLoaders { get; }

    public OutputSaverManager OutputSavers { get; }

    public PostProcessManager PostProcesses { get; }

    public PipelineManager Pipelines { get; }

    public L10NManager L10N { get; }

    public ValidatorManager Validators { get; }

    private RunSession(Dictionary<string, string> options, RunSession parent = null, MessageCatalog messages = null)
    {
        SourceFiles = parent?.SourceFiles.Fork() ?? new();
        Env = new EnvManager(options ?? new Dictionary<string, string>());
        Validation = new ValidationSession(Env, parent?.Validation.Messages ?? messages);
        CustomBehaviour = parent?.CustomBehaviour.Fork() ?? new CustomBehaviourManager(Validation.Messages);
        Templates = parent?.Templates.Fork() ?? new TemplateManager(Validation.Messages);
        CodeFormat = new CodeFormatManager(CustomBehaviour);
        CodeTargets = new CodeTargetManager(CustomBehaviour);
        DataTargets = new DataTargetManager(CustomBehaviour);
        DataLoaders = new DataLoaderManager(CustomBehaviour, Validation, SourceFiles);
        OutputSavers = new OutputSaverManager(CustomBehaviour, Env);
        PostProcesses = new PostProcessManager(CustomBehaviour);
        Pipelines = new PipelineManager(CustomBehaviour);
        L10N = new L10NManager(CustomBehaviour);
        Validators = new ValidatorManager(CustomBehaviour, Env, Validation);
        Schema = new SchemaManager(CustomBehaviour, Env, DataLoaders, Validators);
    }

    public RunSession CreateChild()
    {
        var child = new RunSession(Env.SnapshotOptions(), this) { Config = Config?.Fork() };
        child.Schema.CopyRegistrationsFrom(Schema);
        child.CodeFormat.CopyDefaultsFrom(CodeFormat);
        return child;
    }

    public static RunSession Create(Dictionary<string, string> options, MessageCatalog messages = null)
    {
        var session = new RunSession(options, messages: messages);
        session.Templates.Init();
        foreach (var type in s_builtinTypes.Value)
        {
            session.CustomBehaviour.RegisterType(type);
            session.Schema.RegisterLoaderType(type);
        }
        session.CodeFormat.PostInit();
        return session;
    }

    // Cache only type metadata. Each run builds its own factories and service instances.
    private static readonly Lazy<Type[]> s_builtinTypes = new(() =>
    {
        var core = typeof(RunSession).Assembly;
        // Luban.Modules.props supplies the same names to the hosts as project references.
        var assemblies = core.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "LubanModules")
            .Value.Split('|')
            .Select(Assembly.Load)
            .Prepend(core);
        return assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => !type.IsAbstract && !type.IsInterface)
            .Where(type =>
                type.IsDefined(typeof(BehaviourBaseAttribute), true)
                || type.IsDefined(typeof(SchemaLoaderAttribute), false)
            )
            .ToArray();
    });
}
