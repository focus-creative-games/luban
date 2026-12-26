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

using Luban.CodeTarget;
using Luban.DataTarget;
using Luban.Defs;
using Luban.Diagnostics;
using Luban.OutputSaver;
using Luban.PostProcess;
using Luban.RawDefs;
using Luban.Schema;
using Luban.Validator;
using NLog;

namespace Luban.Pipeline;

[Pipeline("default")]
public class DefaultPipeline : IPipeline
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();

    private LubanConfig _config;

    private PipelineArguments _args;

    private RawAssembly _rawAssembly;

    private DefAssembly _defAssembly;

    private GenerationContext _genCtx;

    private readonly RunSession _session;

    public DefaultPipeline(RunSession session) => _session = session;

    public void Run(PipelineArguments args)
    {
        _args = args;
        _config = args.Config;
        var validation = _session.Validation;
        validation.Start(args);
        try
        {
            LoadSchema();
            PrepareGenerationContext();
            validation.SchemaReady(_genCtx);
        }
        catch
        {
            validation.Stage("schema", "failed", "schema_compilation_failed");
            throw;
        }
        ProcessTargets();
        validation.CheckRequirements();
    }

    protected void LoadSchema()
    {
        string schemaCollectorName = _args.SchemaCollector;
        s_logger.Info("load schema. collector: {}", schemaCollectorName);
        var schemaCollector = _session.Schema.CreateSchemaCollector(schemaCollectorName);
        schemaCollector.SetVariants(_args.Variants);
        schemaCollector.Load(_config);
        _rawAssembly = schemaCollector.CreateRawAssembly();
    }

    protected void PrepareGenerationContext()
    {
        s_logger.Debug("prepare generation context");
        _genCtx = new GenerationContext(
            _config,
            _session.Env,
            _session.Validation,
            _session.DataLoaders,
            _session.L10N,
            _session.SourceFiles
        );
        _session.GenerationContext = _genCtx;
        _defAssembly = new DefAssembly(
            _rawAssembly,
            _args.Target,
            _args.OutputTables,
            _config.Groups,
            _args.Variants,
            _session.Validators,
            Utils.TimeZoneUtil.GetTimeZone(_args.TimeZone)
        );

        var generationCtxBuilder = new GenerationContextBuilder
        {
            Assembly = _defAssembly,
            IncludeTags = _args.IncludeTags,
            ExcludeTags = _args.ExcludeTags,
            TimeZone = _args.TimeZone,
        };
        _genCtx.Init(generationCtxBuilder);
    }

    protected void LoadDatas()
    {
        _genCtx.LoadDatas();
        DoValidate();
        ProcessL10N();
    }

    protected void DoValidate()
    {
        s_logger.Info("validation begin");
        var v = new DataValidatorContext(_genCtx);
        v.ValidateTables(_genCtx.Tables);
        _session.Validation.Complete();
        s_logger.Info("validation end");
    }

    protected void ProcessL10N()
    {
        if (_genCtx.TextProvider != null)
        {
            _genCtx.TextProvider.ProcessDatas();
        }
    }

    protected void ProcessTargets()
    {
        // Finish loading before starting output tasks: a failed load must not leave writers running.
        if (
            _args.ForceLoadTableDatas
            || _args.DataTargets.Count > 0
            || !string.IsNullOrWhiteSpace(_session.Env.GetOptionRaw("validation.requiredChecks"))
        )
        {
            LoadDatas();
        }
        _session.Validation.CheckRequirements();
        if (_session.Validation.RequirementsFailed)
        {
            return;
        }

        var tasks = new List<Task>();
        foreach (string target in _args.CodeTargets)
        {
            string codeTargetName = target;
            tasks.Add(
                Task.Run(() =>
                {
                    ICodeTarget m = _session.CodeTargets.CreateCodeTarget(
                        codeTargetName,
                        new CodeTargetContext(
                            codeTargetName,
                            _genCtx,
                            _session.Env,
                            _session.CodeFormat,
                            _session.Templates
                        )
                    );
                    ProcessCodeTarget(codeTargetName, m);
                })
            );
        }

        if (_args.DataTargets.Count > 0)
        {
            string dataExporterName = _session.Env.GetOptionOrDefault(
                "",
                BuiltinOptionNames.DataExporter,
                true,
                "default"
            );
            s_logger.Debug("dataExporter: {}", dataExporterName);
            IDataExporter dataExporter = _session.DataTargets.CreateDataExporter(dataExporterName);
            foreach (string mission in _args.DataTargets)
            {
                IDataTarget dataTarget = _session.DataTargets.CreateDataTarget(mission, _genCtx, _session.Env);
                tasks.Add(Task.Run(() => ProcessDataTarget(mission, dataExporter, dataTarget)));
            }
        }
        Task.WaitAll(tasks.ToArray());
    }

    protected void ProcessCodeTarget(string name, ICodeTarget codeTarget)
    {
        s_logger.Info("process code target:{} begin", name);
        var outputManifest = new OutputFileManifest(name, OutputType.Code);
        codeTarget.ValidateDefinition(_genCtx);
        codeTarget.Handle(_genCtx, outputManifest);

        outputManifest = PostProcess(BuiltinOptionNames.CodePostprocess, outputManifest);
        Save(outputManifest);
        s_logger.Info("process code target:{} end", name);
    }

    protected OutputFileManifest PostProcess(string familyName, OutputFileManifest manifest)
    {
        string name = manifest.TargetName;
        if (_session.Env.TryGetOption(name, familyName, true, out string postProcessName))
        {
            var newManifest = new OutputFileManifest(name, manifest.OutputType);
            _session.PostProcesses.GetPostProcess(postProcessName).PostProcess(manifest, newManifest);
            return newManifest;
        }
        return manifest;
    }

    protected void ProcessDataTarget(string name, IDataExporter mission, IDataTarget dataTarget)
    {
        s_logger.Info("process data target:{} begin", name);
        var outputManifest = new OutputFileManifest(name, OutputType.Data);
        mission.Handle(_genCtx, dataTarget, outputManifest);

        var newManifest = PostProcess(BuiltinOptionNames.DataPostprocess, outputManifest);
        Save(newManifest);
        s_logger.Info("process data target:{} end", name);
    }

    private void Save(OutputFileManifest manifest)
    {
        string name = manifest.TargetName;
        string outputSaverName = _session.Env.GetOptionOrDefault(name, BuiltinOptionNames.OutputSaver, true, "local");
        var saver = _session.OutputSavers.GetOutputSaver(outputSaverName);
        saver.Save(manifest);
    }
}
