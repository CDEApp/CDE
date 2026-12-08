using Autofac;
using cdeLib.Duplicates;
using cdeLib.Entities;
using cdeLib.Infrastructure;
using cdeLib.Infrastructure.Config;

namespace cdeLib.Module;

public class CdelibModule : Autofac.Module
{
    protected override void Load(ContainerBuilder builder)
    {
        // singletons.
        builder.RegisterType<Configuration>().As<IConfiguration>().SingleInstance();
        builder.RegisterType<Logger>().As<ILogger>();
        builder.RegisterType<FindService>().As<IFindService>();
        builder.RegisterType<ApplicationDiagnostics>().As<IApplicationDiagnostics>().SingleInstance();
        builder.RegisterType<OperationCancellation>().SingleInstance();

        builder.RegisterType<Duplication>().InstancePerLifetimeScope();

        // auto-wire properties
        builder.RegisterType<DirEntry>().PropertiesAutowired();

        // Note: SlimMessageBus registration is done in AppContainerBuilder
    }
}