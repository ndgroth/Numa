using System.Text.Encodings.Web;

namespace Numa.Web.Services;

// Keep pairing independent of JavaScript, the authenticated asset pipeline and database startup.
internal static class HomePairingPage
{
    private static readonly string Symbol = Logo("numa-symbol");
    private static readonly string Wordmark = Logo("numa-wordmark");

    private static string Logo(string name)
    {
        using var stream = typeof(SoundPlayback).Assembly.GetManifestResourceStream($"Numa.Images.corporate.{name}.svg")!;
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return "data:image/svg+xml;base64," + Convert.ToBase64String(bytes.ToArray());
    }

    internal static Task ShowAsync(HttpContext context, string message = "")
    {
        var response = context.Response;
        var trusted = HomeReader.TrustedTvAddress(context.RequestServices.GetRequiredService<IConfiguration>(), context.Request.Host.Host);
        var shortcut = trusted is null ? "" :
            $"""<a href="{HtmlEncoder.Default.Encode(trusted)}" rel="noreferrer" autofocus>Open trusted TV address</a>""";
        response.ContentType = "text/html; charset=utf-8";
        response.Headers.ContentSecurityPolicy = "default-src 'none'; img-src data:; style-src 'unsafe-inline'; form-action 'self'; base-uri 'none'; frame-ancestors 'none'";
        return response.WriteAsync($$"""
            <!doctype html>
            <html lang="en"><head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <title>Connect to Numa</title>
              <style>
                {{ReviewStyles.Css}}
                body { margin:0; min-height:100vh; display:grid; place-items:center; padding:5vh 6vw;
                  background:var(--paper); color:var(--navy); font:clamp(18px,1.55vw,52px)/1.45 var(--sans) }
                main { width:min(100%,24em); text-align:center }
                header { display:flex; align-items:center; gap:.68em; justify-content:center }
                h1 { margin:1.15em 0 .4em; font:normal 1.9em/1.1 var(--serif); letter-spacing:-.025em }
                label { display:block; margin:0 auto 1.3em; max-width:20em }
                input,button { display:block; width:100%; font:inherit; border-radius:var(--radius); padding:.6em; color:inherit }
                input { background:var(--surface); border:2px solid var(--control-line); text-align:center; font-size:1.4em;
                  font-variant-numeric:tabular-nums; letter-spacing:.22em; padding-left:.82em }
                button { margin-top:.85em; border:0; cursor:pointer; font-weight:600; color:var(--on-action); background:var(--navy) }
                a { display:inline-block; padding:.45em .75em; margin-bottom:1em; color:var(--navy); font-weight:600 }
                :focus { outline:.16em solid var(--focus-ring); outline-offset:.14em }
                p { margin:1em 0 0; color:var(--red-ink) }
                small { display:block; margin-top:1.15em; color:var(--muted) }
              </style>
            </head><body>
              <main>
                <header><img src="{{Symbol}}" alt="" style="width:2em"><img src="{{Wordmark}}" alt="Numa" style="width:7.7em"></header>
                <h1>Connect this TV</h1>
                {{shortcut}}
                <form method="post" action="/pair" autocomplete="off">
                  <label for="code">Enter the 8-digit code shown on your computer.</label>
                  <input id="code" name="code" type="text" inputmode="numeric" enterkeyhint="go" autocomplete="off"
                         pattern="[0-9]{8}" maxlength="8" required {{(trusted is null ? "autofocus" : "")}}>
                  <button type="submit">Open Numa</button>
                </form>
                <p role="alert">{{HtmlEncoder.Default.Encode(message)}}</p>
                <small>For a new code, open <b>Numa-TV.cmd</b> in the scripts folder on your computer.</small>
              </main>
            </body></html>
            """, context.RequestAborted);
    }
}
