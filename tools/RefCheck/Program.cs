// PZA's Supply Lines: engine reference checker. Author: PZA. Licence: GPLv3 or later.
// Checks every engine member (method, constructor, field) referenced by a built mod DLL against a Meitou release folder.
// Usage: RefCheck <mod.dll> <meitou-release-dir> [--list]
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

bool listAll = args.Contains("--list");
var positional = args.Where(a => a != "--list").ToArray();
if (positional.Length < 2) { Console.Error.WriteLine("Usage: RefCheck <mod.dll> <meitou-release-dir> [--list]"); return 2; }
string mod = positional[0], engineDir = positional[1];

var engine = Directory.GetFiles(engineDir, "Meitou*.dll").ToList();
if (engine.Count == 0) { Console.Error.WriteLine($"No Meitou*.dll in {engineDir}"); return 2; }

var resolver = new PathAssemblyResolver(
    Directory.GetFiles(engineDir, "*.dll")
        .Concat(Directory.GetFiles(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "*.dll")));
using var mlc = new MetadataLoadContext(resolver);

var have = new HashSet<string>(StringComparer.Ordinal);
var types = new HashSet<string>(StringComparer.Ordinal);
foreach (var f in engine)
{
    Assembly a; try { a = mlc.LoadFromAssemblyPath(f); } catch { continue; }
    Type[] ts; try { ts = a.GetTypes(); } catch (ReflectionTypeLoadException e) { ts = e.Types.Where(t => t != null).ToArray()!; }
    foreach (var t in ts)
    {
        string tn = Clean(t.FullName ?? t.Name);
        types.Add(tn);
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        try
        {
            foreach (var m in t.GetMethods(all)) have.Add($"{tn}::{m.Name}({string.Join(",", m.GetParameters().Select(p => Name(p.ParameterType)))})");
            foreach (var c in t.GetConstructors(all)) have.Add($"{tn}::{c.Name}({string.Join(",", c.GetParameters().Select(p => Name(p.ParameterType)))})");
            foreach (var fl in t.GetFields(all)) have.Add($"{tn}::{fl.Name}");
        }
        catch { }
    }
}

using var pe = new PEReader(File.OpenRead(mod));
var md = pe.GetMetadataReader();
var prov = new SigProvider();
int checkedN = 0, bad = 0;
var refs = new List<string>();
foreach (var h in md.MemberReferences)
{
    var r = md.GetMemberReference(h);
    string? parent = r.Parent.Kind switch
    {
        HandleKind.TypeReference => TypeName(md, (TypeReferenceHandle)r.Parent),
        HandleKind.TypeSpecification => Clean(md.GetTypeSpecification((TypeSpecificationHandle)r.Parent).DecodeSignature(prov, null)),
        _ => null,
    };
    if (parent is null || !types.Contains(parent)) continue;
    string name = md.GetString(r.Name);
    string key = r.GetKind() == MemberReferenceKind.Method
        ? $"{parent}::{name}({string.Join(",", r.DecodeMethodSignature(prov, null).ParameterTypes)})"
        : $"{parent}::{name}";
    checkedN++;
    refs.Add(key);
    if (!have.Contains(key)) { bad++; Console.WriteLine("MISSING " + key); }
}

if (listAll)
    foreach (var k in refs.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
        Console.WriteLine("REF " + k);

Console.WriteLine($"{checkedN} engine references checked, {bad} missing");
return bad == 0 ? 0 : 1;

static string Clean(string s) { int i = s.IndexOf('['); s = i >= 0 ? s[..i] : s; return s.Replace('+', '/'); }

static string Name(Type t)
{
    if (t.IsByRef) return Name(t.GetElementType()!) + "&";
    if (t.IsArray) return Name(t.GetElementType()!) + "[]";
    if (t.IsGenericParameter) return (t.DeclaringMethod != null ? "!!" : "!") + t.GenericParameterPosition;
    if (t.IsGenericType) return Clean(t.GetGenericTypeDefinition().FullName!) + "<" + string.Join(",", t.GetGenericArguments().Select(Name)) + ">";
    return Clean(t.FullName ?? t.Name);
}

static string TypeName(MetadataReader md, TypeReferenceHandle h)
{
    var t = md.GetTypeReference(h);
    string n = md.GetString(t.Name), ns = md.GetString(t.Namespace);
    if (t.ResolutionScope.Kind == HandleKind.TypeReference) return TypeName(md, (TypeReferenceHandle)t.ResolutionScope) + "/" + n;
    return Clean(ns.Length > 0 ? ns + "." + n : n);
}

sealed class SigProvider : ISignatureTypeProvider<string, object?>
{
    public string GetArrayType(string e, ArrayShape s) => e + "[]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr";
    public string GetGenericInstantiation(string g, ImmutableArray<string> a) => g + "<" + string.Join(",", a) + ">";
    public string GetGenericMethodParameter(object? c, int i) => "!!" + i;
    public string GetGenericTypeParameter(object? c, int i) => "!" + i;
    public string GetModifiedType(string m, string u, bool r) => u;
    public string GetPinnedType(string e) => e;
    public string GetPointerType(string e) => e + "*";
    public string GetPrimitiveType(PrimitiveTypeCode c) => c switch
    {
        PrimitiveTypeCode.Boolean => "System.Boolean", PrimitiveTypeCode.Byte => "System.Byte", PrimitiveTypeCode.Char => "System.Char",
        PrimitiveTypeCode.Double => "System.Double", PrimitiveTypeCode.Int16 => "System.Int16", PrimitiveTypeCode.Int32 => "System.Int32",
        PrimitiveTypeCode.Int64 => "System.Int64", PrimitiveTypeCode.IntPtr => "System.IntPtr", PrimitiveTypeCode.Object => "System.Object",
        PrimitiveTypeCode.SByte => "System.SByte", PrimitiveTypeCode.Single => "System.Single", PrimitiveTypeCode.String => "System.String",
        PrimitiveTypeCode.UInt16 => "System.UInt16", PrimitiveTypeCode.UInt32 => "System.UInt32", PrimitiveTypeCode.UInt64 => "System.UInt64",
        PrimitiveTypeCode.UIntPtr => "System.UIntPtr", PrimitiveTypeCode.Void => "System.Void", PrimitiveTypeCode.TypedReference => "System.TypedReference",
        _ => c.ToString(),
    };
    public string GetSZArrayType(string e) => e + "[]";
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k)
    {
        var t = r.GetTypeDefinition(h); var ns = r.GetString(t.Namespace);
        return (ns.Length > 0 ? ns + "." : "") + r.GetString(t.Name);
    }
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k)
    {
        var t = r.GetTypeReference(h); string n = r.GetString(t.Name);
        if (t.ResolutionScope.Kind == HandleKind.TypeReference) return GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, k) + "/" + n;
        var ns = r.GetString(t.Namespace);
        return ns.Length > 0 ? ns + "." + n : n;
    }
    public string GetTypeFromSpecification(MetadataReader r, object? c, TypeSpecificationHandle h, byte k) =>
        r.GetTypeSpecification(h).DecodeSignature(this, c);
}
