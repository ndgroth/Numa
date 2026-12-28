using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;

namespace Numa.Checks;

internal static partial class ParticipationChecks
{
    internal static async Task ExchangeEditorAsync()
    {
        var (source,original)=PrivateFixture();
        var room=original.Scenes[1];
        var booth=room with
        {
            Speech=[],Choices=[room.Choices[0],room.Choices[^1]],
            Participants=room.Participants.Select(p=>p with {CanConverse=p.PersonId=="roy"}).ToList()
        };
        var draft=original with
        {
            PrivateDecisions=null,Scenes=[original.Scenes[0],booth,original.Scenes[2],original.Scenes[3]]
        };
        const string answer="No. The reel stays here.";
        const string gesture="He rested a hand on the spool.";
        Dictionary<string,StringValues> fields=new()
        {
            ["exchange.mode"]="approve",["exchange.slot"]="0",["exchange.target"]="roy",
            ["exchange.cue"]="Roy replied to Ina.",["exchange.act"]="demand",["exchange.topic"]="expression",
            ["exchange.expression"]="Release the velin",["exchange.decision"]="decline",
            ["exchange.reply"]=answer,["exchange.second"]="No. I am keeping the recording.",
            ["exchange.publicReply"]="No. The studio keeps the reel.",["exchange.gesture"]=gesture,
            ["exchange.insist"]="I said no.",["exchange.apology"]="I heard your apology.",
            ["exchange.withdraw"]="You have withdrawn the request.",["exchange.explain"]="That changes nothing.",
            ["exchange.reviewed"]="yes",["exchange.gestureReviewed"]="yes",["exchange.trust"]="2",
            ["exchange.allowWording"]="yes",["exchange.laterOrder"]="4",["exchange.laterChoice"]="2",
            ["exchange.stage"]="apology"
        };
        var saved=await EditPrivateSceneAsync(draft,source,1,fields);
        var scene=saved.Book.Scenes.Single(s=>s.Exchanges!=null);
        var linked=saved.Book.Scenes.SelectMany(s=>s.Actions).Single(a=>a.ExchangeRequires!=null);
        Check.That(saved.Form.Contains("name=\"exchange.gestureReviewed\"") &&
            saved.Form.Contains("name=\"exchange.reply\"") && saved.Reopened.Contains(answer) &&
            saved.Reopened.Contains(gesture) && saved.Reopened.Contains("Withdraw this approval") &&
            saved.Book.FormatVersion==BookEdition.ExchangeFormat &&
            scene.Exchanges is [{TargetId:"roy",Expression:"Release the velin",Reply:answer,Gesture:gesture,
                TrustCost:2,AllowWording:true}] && linked.Label==Reschedule &&
            linked.ExchangeRequires==new ExchangeCondition(scene.Id,1,"apology"),
            "the real scene form saves a cited reply, reopens it and binds the later choice after a local rebuild");

        StudioDraft Apply(StudioDraft input,params (string Key,string Value)[] edits)
        {
            var form=new Dictionary<string,StringValues>(fields);
            foreach(var (key,value) in edits) form["exchange."+key]=value;
            return ExchangeEdit.Apply(input,1,new FormCollection(form));
        }
        var approved=Apply(draft);
        foreach(var (key,value) in new[]{("reviewed",""),("gestureReviewed",""),("target","ina"),("target","bea"),
            ("cue","Uncited moment"),("laterOrder","1"),("laterChoice","0"),("stage","")})
            Check.Throws<InvalidDataException>(()=>Apply(draft,(key,value)),"reject unsafe exchange field "+key);
        Check.Throws<InvalidDataException>(()=>Apply(draft,("topic","intimacy"),("expression",""),("decision","acknowledge")),
            "an exchange cannot approve an intimate act");
        Check.Throws<InvalidDataException>(()=>Apply(approved),"a duplicate approval must be revised in place");
        var changed=approved with {Scenes=[..approved.Scenes]};
        changed.Scenes[1]=booth with {Participants=room.Participants};
        Check.Throws<InvalidDataException>(()=>Apply(changed,("slot","1"),("target","bea")),
            "a newly eligible speaker cannot inherit the saved wording");
        Check.Throws<InvalidDataException>(()=>EditionCompiler.Rehearse(changed,source,["ina"]),
            "changed listeners invalidate the earlier approval even with the same cue");
        var revised=Apply(approved,("slot","1"),("reply","No. I need that copy here."));
        Check.That(revised.Exchanges is [{Rule.Reply:"No. I need that copy here."}],
            "reapproval replaces only the selected binding");
        var removed=await EditPrivateSceneAsync(revised,source,1,new()
            {["exchange.mode"]="withdraw",["exchange.slot"]="1"});
        Check.That(removed.Book.Scenes.All(s=>s.Exchanges==null && s.Actions.All(a=>a.ExchangeRequires==null)) &&
            !removed.Reopened.Contains("I need that copy here."),"withdrawal also releases the linked choice");
        await ExchangeAppraisalAsync(draft,source,fields);
        await ConfrontationEditorAsync(fields);
        Console.WriteLine("Passed Studio reply approval, discreet address, listener mood, physical limits, local rebuild, later choice and withdrawal.");
    }

    private static async Task ExchangeAppraisalAsync(StudioDraft draft,ImportedBook source,
        Dictionary<string,StringValues> opening)
    {
        const string clip="A steel clip held the tuning card down.";
        const string seal="The top edge was still glued to the desk.";
        const string laugh="He covered his smile with one hand.";
        var room=draft.Scenes[1];
        string text=room.Passage+" "+clip+" "+seal;
        source=source with {Chapters=source.Chapters.Select(c=>c.Number==2 ?
            c with {Paragraphs=[c.Paragraphs.Single() with {Text=text}]} : c).ToArray()};
        var cite=room.Evidence[0] with {Quote=text};
        var booth=room with
        {
            Passage=text,Evidence=[cite],
            World=new() {Reality=new(new()
            {
                Dispositions=[new("mirth","roy","emotion","Roy watches.","Roy smiles."),
                    new("temper","roy","emotion","Roy listens.","Roy frowns."),
                    new("nerves","ina","emotion","Ina waits.","Ina trembles.")]
            },"inferred",cite with {Quote="Roy replied to Ina."})}
        };
        draft=draft with
        {
            Scenes=[..draft.Scenes],Facts=[new(){Id="clip",Kind="condition",Label=clip,KnownTo=["ina"]},
                new(){Id="unfastened",Kind="event",Label="The clip came loose."},
                new(){Id="seal",Kind="condition",Label=seal,KnownTo=["ina"]},
                new(){Id="informed",Kind="knowledge",Label="Roy saw the clip.",KnownTo=["roy"]},
                new(){Id="recognized",Kind="knowledge",Label="Roy knows the stage name.",KnownTo=["roy"]},
                new(){Id="shared",Kind="knowledge",Label="They discussed the stage name.",KnownTo=["roy","ina"]}]
        };
        draft.Scenes[1]=booth;
        Dictionary<string,StringValues> fields=new(opening)
        {
            ["exchange.act"]="provocation",["exchange.topic"]="general",["exchange.expression"]="",
            ["exchange.reply"]="No, Ina. Leave the card alone.",["exchange.second"]="No. Leave it there.",
            ["exchange.publicReply"]="No. We still need the card.",["exchange.gesture"]="",
            ["exchange.address.mode"]="approve",["exchange.address.public"]="Ina",
            ["exchange.address.company"]="Roy replied to Ina.",
            ["exchange.address.withheld"]="Marlowe\r\nThe night singer",["exchange.address.recognition"]="recognized",
            ["exchange.address.disclosure"]="shared",["exchange.address.private"]="No, Marlowe. Leave the card there.",
            ["exchange.appraisal.mode"]="approve",["exchange.appraisal.reviewed"]="yes",
            ["exchange.appraisal.good"]="mirth",["exchange.appraisal.bad"]="temper",
            ["exchange.appraisal.amused"]="No. A good try, though.",["exchange.appraisal.laugh"]=laugh,
            ["exchange.appraisal.publicAmused"]="No. A good try.",["exchange.appraisal.publicAngry"]="No. Stand back.",
            ["exchange.appraisal.angry"]="No. Enough.",["exchange.appraisal.dismissal"]="No. That would never work.",
            ["exchange.appraisal.capability"]="approve",["exchange.appraisal.key"]="Lift the tuning card",
            ["exchange.appraisal.claim"]="lift the tuning card",["exchange.appraisal.physical"]="1",
            ["exchange.appraisal.limit0.duration"]="temporary",["exchange.appraisal.limit0.evidence"]=clip,
            ["exchange.appraisal.limit0.fact"]="clip",["exchange.appraisal.limit0.release"]="unfastened",
            ["exchange.appraisal.limit0.disclosure"]="informed",["exchange.appraisal.limit1.duration"]="ongoing",
            ["exchange.appraisal.limit1.evidence"]=seal,["exchange.appraisal.limit1.fact"]="seal"
        };
        var approved=Apply(draft);
        var saved=await EditPrivateSceneAsync(draft,source,1,fields);
        var scene=saved.Book.Scenes.Single(s=>s.Exchanges!=null);
        Check.That(saved.Form.Contains("name=\"exchange.appraisal.limit1.disclosure\"") &&
            saved.Form.Contains("name=\"exchange.appraisal.physical\"") && saved.Reopened.Contains(laugh) &&
            saved.Reopened.Contains("value=\"informed\"") && saved.Reopened.Contains("value=\"lift the tuning card\"") &&
            scene.Exchanges?.Single().Appraisal is {GoodMood:"mirth",BadMood:"temper",Laugh:laugh,
                PublicAmused:"No. A good try.",PublicAngry:"No. Stand back.",
                Claim:"lift the tuning card",Capability.Limits:[{Fact:"clip",ReleaseFact:"unfastened",DisclosureFact:"informed"},
                    {Fact:"seal",DisclosureFact:null}]} &&
            scene.Actions.Single(a=>a.CapabilityRule!=null) is {Label:Gesture,CapabilityRule:1},
            "the scene editor keeps mood, two independent physical limits and disclosure separate");
        Check.That(saved.Form.Contains("name=\"exchange.address.withheld\"") &&
            saved.Reopened.Contains("No, Marlowe. Leave the card there.") &&
            scene.Exchanges?.Single().Address?.CompanyCue=="Roy replied to Ina." &&
            scene.Exchanges?.Single().Address is {PublicName:"Ina",Withheld:["Marlowe","The night singer"],
                RecognitionFact:"recognized",DisclosureFact:"shared",PrivateReply:"No, Marlowe. Leave the card there."},
            "the form keeps recognition separate from a later shared disclosure");
        StudioDraft Apply(StudioDraft input,params (string Key,string Value)[] edits)
        {
            var post=new Dictionary<string,StringValues>(fields);
            foreach(var (key,value) in edits) post["exchange."+key]=value;
            return ExchangeEdit.Apply(input,1,new FormCollection(post));
        }
        foreach(var (key,value) in new[]{("appraisal.good","nerves"),("appraisal.bad","mirth"),("appraisal.claim",""),
            ("appraisal.reviewed",""),("gestureReviewed",""),("appraisal.limit1.evidence","Uncited evidence"),
            ("appraisal.requireAnger","yes"),("appraisal.physical","2"),("appraisal.capability",""),
            ("address.withheld",""),("address.disclosure","")})
            Check.Throws<InvalidDataException>(()=>Apply(draft,(key,value)),"reject unsafe appraisal field "+key);
        var prior=approved.Exchanges!.Single();
        var preserved=Apply(approved,("slot","1"),("appraisal.mode",""),("address.mode",""));
        Check.That(preserved.Exchanges!.Single().Rule.Appraisal==prior.Rule.Appraisal &&
            preserved.Exchanges!.Single().Rule.Address==prior.Rule.Address &&
            preserved.Exchanges!.Single().PhysicalChoice==1,"ordinary replacement keeps the reviewed appraisal and address");
        var complex=prior.Rule.Appraisal!.Capability! with
        {
            Limits=[prior.Rule.Appraisal.Capability!.Limits[0] with {Disclosure=new("roy","Check the clip.","prior")}]
        };
        var imported=approved with {Exchanges=[prior with {Rule=prior.Rule with
            {Appraisal=prior.Rule.Appraisal with {Capability=complex}}}]};
        Check.Throws<InvalidDataException>(()=>Apply(imported,("slot","1")),"local controls cannot overwrite a direct disclosure");
        Check.That(Apply(imported,("slot","1"),("appraisal.capability","")).Exchanges!.Single()
            .Rule.Appraisal!.Capability==complex,"an imported capability survives another mood review intact");
        Check.That(Apply(approved,("slot","1"),("appraisal.capability","clear")).Exchanges is
            [{PhysicalChoice:null,Rule.Appraisal:{Capability:null,Claim:null,Dismissal:null,GoodMood:"mirth"}}],
            "explicit removal disconnects only the physical requirement");
        Check.That(Apply(approved,("slot","1"),("address.mode","clear")).Exchanges is
            [{Rule.Address:null,PhysicalChoice:1}],"clearing the form of address leaves the physical choice intact");
    }
}
