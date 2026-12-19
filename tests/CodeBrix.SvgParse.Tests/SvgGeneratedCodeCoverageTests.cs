using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using CodeBrix.SvgParse;
using Xunit;

namespace CodeBrix.SvgParse.Tests;

/// <summary>
/// Tests that the committed code in src/CodeBrix.SvgParse/Generated still matches the
/// [SvgElement] and [SvgAttribute] annotations in the compiled library. A failure here
/// means that the generation tool has to be re-run (see MAINTAINER-README.txt).
/// </summary>
public class SvgGeneratedCodeCoverageTests
{
    private const string Fix =
        "The generated code is out of date - run: dotnet run --project " +
        "tools/svg_element_generation/CodeBrix.SvgParse.CodeGenerator";

    private static readonly List<Type> ElementTypes = typeof(SvgElement).Assembly.GetTypes()
        .Where(t => typeof(SvgElement).IsAssignableFrom(t) && !t.IsGenericType)
        .ToList();

    [Fact]
    public void ElementRegistrations_MatchSvgElementAttributes()
    {
        var expected = ElementTypes
            .Where(t => !t.IsAbstract)
            .Select(t => (Type: t, Name: t.GetCustomAttribute<SvgElementAttribute>(false)?.ElementName))
            .Where(e => !string.IsNullOrEmpty(e.Name))
            .Select(e => $"{e.Name} -> {e.Type.FullName}")
            .Order(StringComparer.Ordinal)
            .ToList();

        var actual = new SvgElementFactory().AvailableElementsDictionary
            .SelectMany(pair => pair.Value.Select(type => $"{pair.Key} -> {type.FullName}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.NotEmpty(expected);
        Assert.True(expected.SequenceEqual(actual), Fix + Differences(expected, actual));
    }

    [Fact]
    public void PropertyDescriptors_MatchSvgAttributeAnnotations()
    {
        var expected = new List<string>();
        var actual = new List<string>();

        foreach (var type in ElementTypes)
        {
            const BindingFlags declared = BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

            foreach (var member in type.GetMembers(declared).Where(m => m is PropertyInfo or EventInfo))
            {
                var annotation = member.GetCustomAttributesData()
                    .FirstOrDefault(a => a.AttributeType == typeof(SvgAttributeAttribute));
                if (annotation is null) continue;

                var arguments = annotation.ConstructorArguments;
                var nameSpace = arguments.Count == 2 ? (string)arguments[1].Value : SvgNamespaces.SvgNamespace;
                var valueType = member is PropertyInfo property ? property.PropertyType : ((EventInfo)member).EventHandlerType;

                expected.Add(Describe(type, (string)arguments[0].Value, nameSpace,
                    DeclaredConverter(member) ?? DeclaredConverter(valueType)));
            }

            var table = (IDictionary<string, ISvgPropertyDescriptor>)type
                .GetField(type.Name + "Properties", declared)?.GetValue(null);
            if (table is null) continue;

            foreach (var descriptor in table.Values)
            {
                actual.Add(Describe(type, descriptor.AttributeName, descriptor.AttributeNamespace,
                    descriptor.Converter?.GetType().FullName));
            }
        }

        // Without a [TypeConverter] attribute the tool picks the framework's converter,
        // so the converter is only compared where one is declared.
        var unconverted = expected.Where(e => e.EndsWith('|')).ToHashSet(StringComparer.Ordinal);
        actual = actual
            .Select(a => a[..(a.LastIndexOf('|') + 1)] is var key && unconverted.Contains(key) ? key : a)
            .Order(StringComparer.Ordinal)
            .ToList();
        expected.Sort(StringComparer.Ordinal);

        Assert.NotEmpty(expected);
        Assert.True(expected.SequenceEqual(actual), Fix + Differences(expected, actual));
    }

    private static string Describe(Type type, string name, string nameSpace, string converter) =>
        $"{type.FullName}|{name}|{nameSpace}|{converter}";

    private static string DeclaredConverter(MemberInfo member)
    {
        var typeName = member.GetCustomAttribute<TypeConverterAttribute>(false)?.ConverterTypeName;
        return string.IsNullOrEmpty(typeName) ? null : typeName.Split(',')[0];
    }

    private static string Differences(IReadOnlyCollection<string> expected, IReadOnlyCollection<string> actual) =>
        Environment.NewLine + "Missing: " + string.Join(", ", expected.Except(actual)) +
        Environment.NewLine + "Unexpected: " + string.Join(", ", actual.Except(expected));
}
