using System.Reflection;
using NetArchTest.Rules;
using Shop.Application.Common;

namespace Shop.ArchitectureTests;

/// <summary>Проверяют правила Clean Architecture: зависимости направлены только внутрь.</summary>
public class ArchitectureTests
{
    private static readonly Assembly Domain = typeof(Shop.Domain.Common.Entity).Assembly;
    private static readonly Assembly Application = typeof(IHandler<,>).Assembly;
    private static readonly Assembly Infrastructure = typeof(Shop.Infrastructure.DependencyInjection).Assembly;

    private const string DomainNs = "Shop.Domain";
    private const string ApplicationNs = "Shop.Application";
    private const string InfrastructureNs = "Shop.Infrastructure";
    private const string WebApiNs = "Shop.WebApi";

    [Fact]
    public void Domain_does_not_depend_on_other_layers_or_frameworks()
    {
        var result = Types.InAssembly(Domain).ShouldNot()
            .HaveDependencyOnAny(ApplicationNs, InfrastructureNs, WebApiNs, "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore")
            .GetResult();
        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void Application_does_not_depend_on_Infrastructure_or_WebApi()
    {
        var result = Types.InAssembly(Application).ShouldNot()
            .HaveDependencyOnAny(InfrastructureNs, WebApiNs, "Microsoft.AspNetCore")
            .GetResult();
        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_WebApi()
    {
        var result = Types.InAssembly(Infrastructure).ShouldNot().HaveDependencyOn(WebApiNs).GetResult();
        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void Every_handler_is_a_public_sealed_class()
    {
        var handlers = Application.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } &&
                        t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IHandler<,>)))
            .ToList();

        Assert.NotEmpty(handlers);
        var bad = handlers.Where(t => !t.IsPublic || !t.IsSealed).Select(t => t.FullName).ToList();
        Assert.True(bad.Count == 0, "Обработчики должны быть public sealed: " + string.Join(", ", bad));
    }

    [Fact]
    public void Every_handler_name_ends_with_Handler()
    {
        var bad = Application.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } &&
                        t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IHandler<,>)) &&
                        !t.Name.EndsWith("Handler"))
            .Select(t => t.FullName).ToList();
        Assert.True(bad.Count == 0, "Имя обработчика должно оканчиваться на Handler: " + string.Join(", ", bad));
    }

    [Fact]
    public void Every_request_type_has_exactly_one_handler()
    {
        var pairs = Application.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false })
            .SelectMany(t => t.GetInterfaces().Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IHandler<,>)))
            .Select(i => i.GetGenericArguments()[0])
            .GroupBy(t => t)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key.Name)
            .ToList();
        Assert.True(pairs.Count == 0, "Для запроса найдено несколько обработчиков: " + string.Join(", ", pairs));
    }

    [Fact]
    public void Payment_provider_implementations_live_in_Infrastructure_not_Application()
    {
        var inApplication = Application.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(Shop.Application.Features.Orders.IPaymentProvider).IsAssignableFrom(t))
            .Select(t => t.FullName).ToList();
        Assert.True(inApplication.Count == 0, "Провайдеры оплаты должны быть в Infrastructure: " + string.Join(", ", inApplication));

        var inInfrastructure = Infrastructure.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(Shop.Application.Features.Orders.IPaymentProvider).IsAssignableFrom(t));
        Assert.NotEmpty(inInfrastructure);
    }

    private static string Describe(TestResult result) =>
        result.IsSuccessful ? "" : "Нарушают правило: " + string.Join(", ", result.FailingTypeNames ?? []);
}
