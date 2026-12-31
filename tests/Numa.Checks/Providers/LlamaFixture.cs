namespace Numa.Checks;

// Model IDs, metadata and usage are separate from the assistant's text.
// The same shapes exercise both the local router and the inference gateway.
internal static class LlamaFixture
{
    internal static object Catalog(string alias, bool loaded=true, string? digest=null) =>
        new { data=new[] { Model(alias,loaded,digest) } };

    internal static object Model(string alias,bool loaded=true,string? digest=null,bool remote=false) =>
        new
        {
            id=alias,owned_by=remote ? "external" : "llamacpp",
            meta=new { size=4200, digest=digest??alias, n_expert=64, n_expert_used=8 },
            status=new { value=loaded ? "loaded" : "unloaded" }
        };

    internal static object Completion(string alias,string content,string finish="stop",object? usage=null,
        double? loadMs=null) =>
        new
        {
            model=alias,
            choices=new[] { new { finish_reason=finish,message=new { role="assistant",content } } },
            usage, timings=new { load_ms=loadMs }
        };
}
