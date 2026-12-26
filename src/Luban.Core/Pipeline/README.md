# Explicit execution dependencies

`RunSession` is the composition root for one execution. It creates the option reader,
behaviour registries, loaders, validators, templates and output services. Both CLI hosts use
the same composition. There is no ambient execution scope or current target to enter.

```csharp
var session = RunSession.Create(options);
session.Config = config;
var pipeline = session.Pipelines.CreatePipeline("default", session);
pipeline.Run(arguments);
var report = session.Validation.Report();
```

The session belongs to the orchestration layer. Lower layers declare narrower dependencies:

* `GenerationContext` owns parsed data and indexes and receives its configuration,
  option reader, loader, text-provider registry, validation report and source snapshot.
  Constructing one does not register it anywhere. `SchemaCompilation.Compile(args, session)`
  assembles a ready context; the factory explicitly publishes it on the supplied session.
* `DataValidatorContext` holds the dataset and an immutable `RecordValidationContext`.
  Rule invocations receive a stable table, record, field path and unchecked policy.
  A visitor's traversal stack is local to a table task; validation counters/diagnostics
  are explicitly shared through the thread-safe `ValidationSession`.
* `CodeTargetContext` binds a target name, dataset, options, code-format registry and
  templates. Context-dependent type visitors belong to that target and lazily reuse
  their child visitors. Pure visitors and immutable values may still be static.
* Data targets bind their dataset/options with `Initialize(data, options)`. Code targets
  bind with `Initialize(context)` before definition validation or generation starts.
  Targets are fresh instances per output task. The code-style lazy is thread safe.
* Schema types use their owning `DefAssembly` for groups, namespace and constants.
  Type-mapper helpers require the code-target name explicitly. Parsed date values retain
  the configured time zone, so exporting them does not depend on a current execution.

## Candidate executions

Preview and source-edit validation use child sessions with independent diagnostics,
datasets, configuration (including profiles), tag filters, source overlays, template search paths and behaviour registry dictionaries. Custom argument values supplied by behaviours must be treated as read-only.
They never reset the original report or replace the original data tables. Preview recompiles captured raw definitions with fresh candidate-bound validator instances
without rereading schema files; edit reloads schema and source data through child-bound
factories before commit. Baseline/candidate reports are separate.

Registrations are copied as factory definitions. A custom registration returning the
same mutable object deliberately shares that object: prefer a factory producing a fresh
instance. Parsed templates and compiled default naming styles can be shared as read-only
metadata. Treat the selected configuration and compiled schema as immutable during work.

## Built-in modules

`src/Luban.Modules.props` lists the projects compiled into both CLI hosts and tests.
Core reads that fixed list from its own assembly metadata and scans only Core and the
listed assemblies for behaviour and schema loader attributes. Each session gets fresh
registrations. Copying DLLs into the application directory has no registration effect.

To add a module, create `src/MyModule/MyModule.csproj` referencing Core, add it to
`src/Luban.sln`, and add `<LubanModule Include="MyModule" />` to the list. Use the same
project, directory and assembly name. Rebuild and deploy the full output. Embedded
hosts should import the same props file to reference all required modules.

## Behaviour construction

Constructor injection is supported by `BehaviourActivator` at the family factory boundary.
The factory supplies a concrete set of dependencies; behaviours do not receive a generic
service provider. It chooses the unique longest satisfiable public constructor, rejects
ambiguous/missing dependencies and preserves constructor exceptions. Parameterless
behaviours remain supported when they do not use removed ambient APIs.

For example a validator can declare `(EnvManager options, ValidationSession validation)`;
its `Validate` method obtains the dataset and record location from its explicit
`DataValidatorContext`. Report failures with `ctx.Fail`/`DataValidatorBase.Fail`; the old
generation-context failure hook was removed.

Generated-template extensions with instance dependencies derive from
`BoundTemplateExtension`, which exposes bound methods under the existing Scriban names.
Custom pipelines can accept `RunSession` in their constructor. Embedded callers should
replace scope entry/static manager access with the supplied session's factory methods.

Run `python tests/scripts/check-runtime-dependencies.py` to reject ambient APIs and
thread-local execution state. Only the two allocation-only thread-local buffers and third-party runtime
support sources are exempt. Use `buffer.ReadString(cacheFinder)` for per-read string caching.
The shared buffer pool limit is constant. Copy `DataInspection.JsonOptions` before customization.

Logging setup remains host-owned. Pass `messages: new MessageCatalog("zh")` to
`RunSession.Create` to select a language. Children inherit the immutable catalog. Standalone
exceptions use English. Render their keys and arguments through `session.Validation.Report(error)`
for localized diagnostics. Loader, bean schema loader and text editor constructors may request
a `MessageCatalog`. Watch notifications belong to each CLI watch loop.
