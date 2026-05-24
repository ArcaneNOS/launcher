using Mono.Cecil;
using Mono.Cecil.Rocks;

namespace Launcher.Obfuscator.Passes;

/// <summary>
/// Renames eligible types, methods, fields, and properties to visually identical Unicode garbage.
/// Cecil's Definition objects are mutable; updating .Name (and .Namespace for types) makes
/// every reference in the same module resolve to the new name automatically — Cecil writes
/// metadata tokens, not strings, for intra-module references.
///
/// For properties: even on a renamed type, dotPeek shows the public property names (Username,
/// Password, ...). When the type itself is renamed (private/internal nested), nothing in the
/// codebase or XAML can refer to it by name, so we can rename its public properties too. For
/// JSON-serialized types we inject [JsonPropertyName(originalName)] so the on-disk JSON keys
/// don't change — backward-compatible with existing saved files.
/// </summary>
internal sealed class RenamingPass
{
    private readonly ObfuscationContext _ctx;

    public RenamingPass(ObfuscationContext ctx) => _ctx = ctx;

    public void Run()
    {
        var module = _ctx.Module;
        var hasIVT = _ctx.HasInternalsVisibleTo;

        foreach (var type in module.GetAllTypes())
        {
            bool typeIsBeingRenamed = Preservation.CanRenameType(type, hasIVT);

            if (typeIsBeingRenamed)
            {
                // Rename public properties FIRST (while we still know their original names so we
                // can find the auto-property backing fields by name pattern).
                RenamePropertiesOnRenamedType(type);

                type.Name = _ctx.NameAllocator.Next();
                type.Namespace = "";
            }

            foreach (var method in type.Methods)
                if (Preservation.CanRenameMethod(method, hasIVT))
                    method.Name = _ctx.NameAllocator.Next();

            foreach (var field in type.Fields)
                if (Preservation.CanRenameField(field, hasIVT))
                    field.Name = _ctx.NameAllocator.Next();
        }
    }

    private void RenamePropertiesOnRenamedType(TypeDefinition type)
    {
        // Cache the JsonPropertyNameAttribute ctor reference — only import if we need it.
        MethodReference? jsonPropertyNameCtor = null;

        foreach (var prop in type.Properties)
        {
            if (!CanRenameProperty(prop)) continue;

            var originalName = prop.Name;

            // Preserve JSON serialization by injecting [JsonPropertyName(originalName)] when the
            // property doesn't already have one. (If the user authored an explicit override, leave
            // it alone — they had a reason.)
            if (!HasJsonPropertyName(prop))
            {
                jsonPropertyNameCtor ??= ImportJsonPropertyNameCtor();
                if (jsonPropertyNameCtor is null) continue; // System.Text.Json not referenced; skip
                var attr = new CustomAttribute(jsonPropertyNameCtor);
                attr.ConstructorArguments.Add(new CustomAttributeArgument(_ctx.Module.TypeSystem.String, originalName));
                prop.CustomAttributes.Add(attr);
            }

            var newName = _ctx.NameAllocator.Next();

            // Rename the auto-property backing field (compiler emits `<OriginalName>k__BackingField`).
            // If we find it, rename so dotPeek doesn't reveal the original name through the field.
            var backingFieldName = $"<{originalName}>k__BackingField";
            foreach (var field in type.Fields)
            {
                if (field.Name == backingFieldName)
                {
                    field.Name = $"<{newName}>k__BackingField";
                    break;
                }
            }

            // Rename the getter/setter methods. The metadata Property entry will still link to
            // them via direct MethodDefinition references, so the link survives.
            if (prop.GetMethod != null) prop.GetMethod.Name = "get_" + newName;
            if (prop.SetMethod != null) prop.SetMethod.Name = "set_" + newName;

            prop.Name = newName;
        }
    }

    private static bool CanRenameProperty(PropertyDefinition prop)
    {
        // Skip if any accessor is virtual / overrides something — vtable depends on the name +
        // signature pair, and changing the name would break interface or base-class wiring.
        if (prop.GetMethod is { } g && (g.IsVirtual || g.HasOverrides || g.IsAbstract)) return false;
        if (prop.SetMethod is { } s && (s.IsVirtual || s.HasOverrides || s.IsAbstract)) return false;

        // Skip indexers (named `Item` by convention; the C# compiler ties the [DefaultMember]
        // attribute on the type to this property name).
        if (prop.Name == "Item") return false;

        // Skip properties carrying serialization or framework metadata that depends on the
        // property NAME being recognizable.
        if (Preservation.HasPropertyPreservingAttribute(prop)) return false;

        return true;
    }

    private static bool HasJsonPropertyName(PropertyDefinition prop)
    {
        if (!prop.HasCustomAttributes) return false;
        foreach (var ca in prop.CustomAttributes)
            if (ca.AttributeType.FullName == "System.Text.Json.Serialization.JsonPropertyNameAttribute")
                return true;
        return false;
    }

    private MethodReference? ImportJsonPropertyNameCtor()
    {
        // System.Text.Json may or may not be referenced by the target assembly. Try to import the
        // ctor from the loaded version; if it's not available, the caller will skip the rename
        // (better than risking a broken serialization round-trip).
        try
        {
            var type = typeof(System.Text.Json.Serialization.JsonPropertyNameAttribute);
            var ctor = type.GetConstructor(new[] { typeof(string) });
            if (ctor is null) return null;
            return _ctx.Module.ImportReference(ctor);
        }
        catch
        {
            return null;
        }
    }
}
