using Mono.Cecil;

namespace Launcher.Obfuscator;

internal static class Preservation
{
    private static readonly HashSet<string> RenameSkippedAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        // XAML x:Class wires code-behind by full name; BAML Connect writes x:Name fields.
        "Launcher.App",
    };

    public static bool IsRenameSkippedAssembly(string assemblyName)
        => RenameSkippedAssemblies.Contains(assemblyName);

    public static bool CanRenameType(TypeDefinition type, bool hasInternalsVisibleTo)
    {
        if (type.IsPublic || type.IsNestedPublic) return false;
        if (type.IsNestedFamily || type.IsNestedFamilyOrAssembly) return false;
        if (type.IsInterface) return false;
        if (type.IsEnum) return false;
        if (type.HasGenericParameters) return false;
        if (IsCompilerGenerated(type)) return false;
        if (type.IsSpecialName || type.IsRuntimeSpecialName) return false;
        if (type.Name == "<Module>" || type.Name.StartsWith("<")) return false;
        if (HasReservedSuffix(type.Name)) return false;
        if (HasPreservingAttribute(type.CustomAttributes)) return false;
        // If the assembly opens internals to others, skip top-level internal types.
        if (hasInternalsVisibleTo && type.IsNotPublic && !type.IsNested) return false;
        return true;
    }

    public static bool CanRenameMethod(MethodDefinition method, bool hasInternalsVisibleTo)
    {
        if (method.IsPublic) return false;
        if (method.IsFamily || method.IsFamilyOrAssembly) return false;
        if (method.IsConstructor) return false;
        if (method.IsVirtual || method.IsAbstract) return false;
        if (method.IsRuntimeSpecialName || method.IsSpecialName) return false;
        if (method.HasOverrides) return false;
        if (method.IsPInvokeImpl) return false;
        if (method.HasGenericParameters) return false;
        if (IsCompilerGenerated(method)) return false;
        if (method.Name == ".ctor" || method.Name == ".cctor") return false;
        if (HasPreservingAttribute(method.CustomAttributes)) return false;
        if (method.IsGetter || method.IsSetter || method.IsAddOn || method.IsRemoveOn || method.IsFire || method.IsOther) return false;
        if (hasInternalsVisibleTo && method.IsAssembly) return false; // internal but visible to friends
        return true;
    }

    public static bool CanRenameField(FieldDefinition field, bool hasInternalsVisibleTo)
    {
        if (field.IsPublic) return false;
        if (field.IsFamily || field.IsFamilyOrAssembly) return false;
        if (field.IsRuntimeSpecialName || field.IsSpecialName) return false;
        if (field.IsLiteral) return false;
        if (IsCompilerGenerated(field)) return false;
        if (HasPreservingAttribute(field.CustomAttributes)) return false;
        if (field.Name.EndsWith("Property") || field.Name.EndsWith("PropertyKey")) return false;
        if (field.Name.EndsWith("Event")) return false;
        if (hasInternalsVisibleTo && field.IsAssembly) return false;
        return true;
    }

    public static bool CanFlattenMethod(MethodDefinition method)
    {
        if (!method.HasBody) return false;
        if (method.IsConstructor || method.IsAbstract || method.IsPInvokeImpl) return false;
        if (method.IsRuntimeSpecialName) return false;
        if (method.Body.ExceptionHandlers.Count > 0) return false;     // skip try/catch/finally
        if (method.Body.Instructions.Count < 6) return false;
        if (IsCompilerGenerated(method)) return false;                 // async / iterator state machines
        if (method.Body.Variables.Any(v => v.VariableType.IsPinned)) return false;
        return true;
    }

    public static bool IsCompilerGenerated(ICustomAttributeProvider provider)
    {
        if (provider.HasCustomAttributes)
        {
            foreach (var ca in provider.CustomAttributes)
            {
                var n = ca.AttributeType.FullName;
                if (n == "System.Runtime.CompilerServices.CompilerGeneratedAttribute") return true;
            }
        }
        if (provider is MemberReference m)
        {
            if (m.Name.Contains('<') || m.Name.Contains('>')) return true;
            // Members of a compiler-generated type (e.g., MoveNext on an async state machine,
            // or fields of a closure class) inherit that flag — renaming them breaks the runtime.
            if (m.DeclaringType is TypeDefinition declType && IsCompilerGenerated(declType)) return true;
        }
        return false;
    }

    private static bool HasReservedSuffix(string name)
    {
        return name.EndsWith("ViewModel") || name.EndsWith("Page") || name.EndsWith("Window")
            || name.EndsWith("View") || name.EndsWith("Converter") || name.EndsWith("Behavior")
            || name.EndsWith("Attribute");
    }

    public static bool HasPropertyPreservingAttribute(PropertyDefinition prop)
    {
        if (HasPreservingAttribute(prop.CustomAttributes)) return true;
        // [DataContract] on the declaring type doesn't preserve every property by default — only
        // those with [DataMember]. The check above already handles [DataMember] on the property.
        return false;
    }

    private static bool HasPreservingAttribute(Mono.Collections.Generic.Collection<CustomAttribute> attrs)
    {
        if (attrs is null) return false;
        foreach (var ca in attrs)
        {
            var n = ca.AttributeType.FullName;
            if (n == "System.Text.Json.Serialization.JsonPropertyNameAttribute" ||
                n == "System.Text.Json.Serialization.JsonSerializableAttribute" ||
                n == "System.Text.Json.Serialization.JsonConverterAttribute" ||
                n == "System.Text.Json.Serialization.JsonIncludeAttribute" ||
                n == "System.Runtime.Serialization.DataMemberAttribute" ||
                n == "System.Runtime.Serialization.DataContractAttribute" ||
                n == "Newtonsoft.Json.JsonPropertyAttribute" ||
                n == "System.Runtime.InteropServices.ComVisibleAttribute" ||
                n == "Microsoft.Extensions.DependencyInjection.FromKeyedServicesAttribute")
                return true;
        }
        return false;
    }
}
