// English commands are recognized on the reader's own loopback server.
// The recognizer can propose text. Only a separate, recent confirmation
// can submit that same proposal to the usual story action resolver.
const numbers = {one:1,won:1,two:2,to:2,too:2,three:3,tree:3,four:4,for:4,five:5};
const controls = new Map([
    ["stop listening","off"],["microphone off","off"],["stop","off"],["cancel","cancel"],
    ["pause","pause"],["resume","resume"],["continue","resume"],["read aloud","read"],
    ["cinematic","cinematic"],["synematic","cinematic"],["repeat that","repeat"],["repeat","repeat"],
    ["go back","back"],["previous page","back"],["previous sentence","previous"],
    ["next page","next"],["read choices","choices"],["repeat choices","choices"],
    ["confirm","confirm"],["confirm choice","confirm"],["confirm action","confirm"]
]);

export function commandFrom(text,confidence) {
    if (!Number.isFinite(confidence) || typeof text !== "string" || text.length>600) return;
    const phrase = text.trim().toLowerCase().replace(/\s+/g," ").replace(/[.!?]+$/, "");
    const control = controls.get(phrase);
    if (control && confidence >= (control==="confirm" ? .79 : .57)) return {kind:control};
    if (confidence < .67) return;
    // The local recognizer sometimes renders the initial affricate or vowel
    // differently. Allow those variants only for a numbered proposal, never
    // for the confirmation that actually commits an action.
    const pick = /^(?:choose|choice|select|option|choose option|(?:ch|j)(?:oo|ew|u)[sz]e?) (?:number )?([a-z]+|[1-5])$/.exec(phrase);
    if (pick) {
        const n = Object.hasOwn(numbers,pick[1]) ? numbers[pick[1]] : Number(pick[1]);
        if (n>=1 && n<=5) return {kind:"choose",index:n-1};
    }
    const custom = /^(?:custom action|action|try) (.+)$/.exec(phrase);
    if (custom && custom[1].length>=2 && !/[\u0000-\u001f]/.test(custom[1])) return {kind:"custom",text:custom[1]};
}

// Average over the source interval when a device does not offer a 16 kHz
// context. Send one bounded mono PCM16 phrase, no surrounding page data.
export function pcm16(samples, rate) {
    const ratio = rate / 16000, length = Math.floor(samples.length / ratio);
    const view = new DataView(new ArrayBuffer(length*2));
    for (let i=0; i<length; i++) {
        const start = Math.floor(i*ratio), end=Math.max(start+1,Math.floor((i+1)*ratio));
        let sum=0;
        for (let j=start;j<end;j++) sum+=samples[j];
        view.setInt16(i*2,Math.round(32767*Math.max(-1,Math.min(1,sum/(end-start)))),true);
    }
    return view.buffer;
}

let transfer;
const readingId = player => player.pages?.dataset.pageKey?.split("/")[0];
const eligible = element => element && !element.matches(":disabled,[aria-disabled=true]") &&
    !element.closest("[hidden],[inert],[aria-hidden=true]");

function release(mic) {
    if (!mic) return;
    mic.stream?.getTracks().forEach(track=>track.stop());
    mic.gate?.disconnect();
    mic.source?.disconnect();
    mic.context?.close().catch(()=>{});
    mic.prompt?.dispose();
}

export function attachCommands(player,choices,createSpeaker) {
    const root=player.parentElement;
    const panel=player.options.querySelector(".panel");
    const option=document.createElement("section");
    option.className="voice-input";
    option.innerHTML='<hr><label><input type="checkbox"> Voice control</label>'+
        '<p>English · Uses this microphone and local recognition while this tab is visible. No recordings are kept.</p>'+
        '<p>Say “Read aloud”, “Pause”, “Repeat that” or “Go back”. At a decision say “Choose two” or “Action” followed by your own words. After the read-back, say “Confirm” or “Cancel”.</p>';
    panel.append(option);
    const enabled=option.querySelector("input");
    const banner=document.createElement("div");
    banner.className="mic-banner";
    banner.hidden=true;
    banner.innerHTML='<span aria-live="polite"></span><button type="button" aria-label="Turn off microphone">Mic off</button>';
    player.host.shadowRoot.append(banner);
    const status=banner.querySelector("span");
    let mic, suggestion, expire, controller, handing=false;
    const signal=player.listeners.signal;
    const active=()=>!!mic?.gate && !document.hidden && player.isConnected && !signal.aborted &&
        player.dataset.busy!=="yes" && !handing;
    const stamp=()=>[player.pages?.dataset.pageKey,player.pages?.dataset.soundStart,
        player.pages?.dataset.soundEnd,player.sound?.dataset.turn,location.pathname,location.search].join("|");
    const show = message => { status.textContent=message || "Listening"; };
    function clear() { suggestion=null; clearTimeout(expire); }
    function off(message) {
        clear();
        controller?.abort();
        const old=mic;
        mic=undefined;
        enabled.checked=false;
        banner.hidden=true;
        release(old);
        if (message) player.message.textContent=message;
    }
    function listen() {
        if (!active()) return;
        mic.gate.port.onmessage=event=>receive(event.data);
        mic.gate.port.postMessage("listen");
    }
    function attach(next) {
        mic=next;
        player.message.textContent="";
        banner.hidden=false;
        enabled.checked=true;
        player.options.open=false;
        show("Listening");
        for (const track of mic.stream.getTracks()) {
            track.addEventListener("ended",()=>off("Microphone disconnected."),{signal});
        }
        listen();
    }
    async function enable() {
        if (player.dataset.busy==="yes" || document.hidden || player.source.value==="openRouter") {
            enabled.checked=false;
            player.message.textContent="Select Device to use voice control while reading.";
            return;
        }
        const current=mic={};
        try {
            // The browser permission request is issued only from this checkbox.
            const permission=navigator.mediaDevices.getUserMedia({video:false,audio:{
                channelCount:1,echoCancellation:true,noiseSuppression:true,autoGainControl:true}});
            const stream=await permission;
            if (current!==mic || signal.aborted || document.hidden) { release({stream}); return; }
            current.stream=stream;
            current.prompt=createSpeaker();
            const ctx=current.context=new AudioContext();
            await ctx.resume();
            await ctx.audioWorklet.addModule("/sound-library/command-capture.js?v=1");
            if (current!==mic) return;
            current.source=ctx.createMediaStreamSource(stream);
            current.gate=new AudioWorkletNode(ctx,"numa-command-gate",{numberOfOutputs:0});
            current.source.connect(current.gate);
            attach(current);
        } catch {
            if (current===mic) off("Voice control unavailable. Check microphone access and try again.");
        }
    }
    const atDecision = () => !root.hasAttribute("data-more-pages") && !player.speaker &&
        !document.querySelector("dialog[open]");
    async function say(message) {
        show(message);
        const narrator=JSON.parse(player.dataset.narrator || "{}");
        await mic.prompt.read([{text:message,voice:narrator}],undefined,{localOnly:true});
    }
    function canDictate(){
        if (!atDecision() || root.querySelector(".source-intervention")) return false;
        const field=root.querySelector("form.custom-form #custom-action,form.prompt input[name=request]");
        if (!field) return !!root.querySelector(".open-actions[data-listen-choices]") && !player.pages?.hasAttribute("data-voice-cut");
        const form=field.form;
        const target=form?.querySelector("[name=dialogueTarget]");
        return eligible(field) && !field.value.trim() && !target?.value && !field.dataset.target &&
            !form.querySelector('input[type="checkbox"]:checked') && field.getAttribute("aria-label")!=="Your words";
    }
    async function propose(cmd) {
        if (!atDecision()) return show("Finish the passage first.");
        const labels=choices(root).filter(Boolean);
        if (cmd.kind==="choices") {
            if (!labels.length) return show("No choices on this screen.");
            await say(labels.map((label,i)=>(i+1)+". "+label).join(" "));
            show();
            return;
        }
        const custom=cmd.kind==="custom";
        if (custom && !canDictate()) return show("Use an empty action field with Live AI off.");
        const label=custom ? cmd.text : labels[cmd.index];
        if (!label) return show("That option is unavailable.");
        const proposal={stamp:stamp(), index:custom ? -1 : cmd.index, label, labels:JSON.stringify(labels)};
        const current=mic;
        await say((custom ? "Your action. " : "Your choice. ")+label+". Say confirm or cancel.");
        if (!active() || mic!==current || proposal.stamp!==stamp() || !atDecision()) return;
        suggestion=proposal;
        expire=setTimeout(()=>{clear();show("Confirmation expired. Listening.");},18000);
        show("Confirm or cancel · "+label);
    }
    function awaitReplacement() {
        // Blazor can deliver the result of the confirmed turn just before it
        // replaces the passage. Keep the stream muted until that update.
        handing = true;
        const previous=mic;
        setTimeout(()=>{
            if (previous && mic===previous && handing) {
                handing=false;
                show("Check the current page.");
                listen();
            }
        },4500);
    }
    async function confirm(proposal) {
        const custom=proposal.index<0;
        if (!atDecision() || stamp()!==proposal.stamp ||
            JSON.stringify(choices(root).filter(Boolean))!==proposal.labels || custom && !canDictate())
            return show("The options changed. Choose again.");
        if (player.pages) {
            handing=true;
            const key=player.pages.dataset.pageKey;
            let accepted;
            try {
                accepted=await window.numaPages.confirmSpoken(player.pages,key,proposal.index,proposal.label);
            } finally { handing=false; }
            if (!active()) return;
            if (accepted) { show("Continuing…");awaitReplacement();return; }
            // A branch or ending can have a second, explicit warning. Never
            // accept a paid prompt, or a dialog opened by a different action.
            await new Promise(resolve=>setTimeout(resolve,200));
            const dialog = document.querySelector('dialog.decision-review[data-voice-review="unpaid"][open]');
            if (!active() || !dialog || dialog.querySelector("blockquote")?.textContent.trim()!==proposal.label ||
                proposal.stamp!==stamp()) return show("Check the current choices.");
            await say(dialog.querySelector("h2").textContent+" "+dialog.querySelector("p").textContent+
                " Say confirm or cancel.");
            if (!active() || !dialog.open || stamp()!==proposal.stamp) return;
            suggestion={...proposal,dialog};
            expire=setTimeout(()=>{clear();show("Confirmation expired.");},18000);
            return;
        }
        // Studio uses ordinary, revision-checked forms. Preserve its anti-forgery
        // controls and let the existing handlers resolve the approved action.
        if (custom) {
            const field=root.querySelector("form.prompt input[name=request]");
            if (eligible(field)) {
                field.value=proposal.label;
                off();
                field.form.requestSubmit();
            }
        } else {
            const cut=root.querySelector(".source-intervention");
            const buttons=[...(cut??root).querySelectorAll(":scope > form > button.choice[name=action],:scope > details form button.choice[name=action]")].filter(eligible).slice(0,4);
            const keep=cut?.querySelector(":scope > a.button");
            if (eligible(keep)) buttons.push(keep);
            const button=buttons[proposal.index];
            if (button && button.textContent.trim()===proposal.label) {off();button.click();}
            else show("Check the current choices.");
        }
    }
    async function handle(cmd) {
        const pending=suggestion;
        clear();
        if (pending?.dialog) {
            const {dialog,label}=pending;
            if (!dialog.open || dialog.dataset.voiceReview!=="unpaid" || pending.stamp!==stamp() ||
                dialog.querySelector("blockquote")?.textContent.trim()!==label) return;
            if (cmd?.kind==="confirm") {
                const button=dialog.querySelector("button[data-scene-request]");
                if (eligible(button)) { awaitReplacement();button.click(); }
            } else if (cmd?.kind==="cancel") dialog.querySelector("button[autofocus]")?.click();
            else if (cmd?.kind==="off") off();
            else show("Please review the decision on screen.");
            return;
        }
        if (!cmd || cmd.kind==="cancel") return show(cmd ? "Cancelled. Listening." : "Please repeat the command.");
        if (cmd.kind==="off") {player.stop();off();return;}
        if (cmd.kind==="confirm") return pending ? confirm(pending) : show("No action awaiting confirmation.");
        if (pending) return show("Cancelled. Listening.");
        switch(cmd.kind) {
            case "pause": player.setPaused(true); break;
            case "resume": if (player.speaker) player.setPaused(false); else void player.read(false); break;
            case "cinematic":
            case "read":
                if (!player.speaker) void player.read(cmd.kind==="cinematic");
                break;
            case "previous":
                if (player.speaker) player.replay();
                else if (player.anchor!=null) void player.read(false,player.anchor);
                else show("No previous sentence.");
                break;
            case "repeat": {
                const word=player.anchor??mic.lastSentence;
                const cinema=player.speaker?player.cinema:mic.cinematic;
                player.stop();
                void player.read(!!cinema,word);
                break;
            }
            case "back":
            case "next": {
                const button=root.querySelector(cmd.kind==="back"?"[data-previous-page]":"[data-next-page]");
                if (!eligible(button)) return show("No page in that direction.");
                const cinema=player.cinema;
                player.stop();
                button.click();
                void player.read(cinema);
                break;
            }
            default:return propose(cmd);
        }
        show();
    }
    async function receive(samples) {
        if (!active()) return;
        const current=mic, page=stamp(), speaking=!!player.speaker;
        try {
            if (!(samples instanceof Float32Array)) { clear();return show("Please use a shorter phrase."); }
            const dialog=document.querySelector("dialog[open]");
            if (player.announcing || dialog && dialog!==suggestion?.dialog) return;
            controller=new AbortController();
            const response=await fetch("/sound-library/recognize-command",{
                method:"POST",cache:"no-store",headers:{"Content-Type":"application/octet-stream","X-Numa-Speech":"1"},
                body:pcm16(samples,current.context.sampleRate),
                signal:AbortSignal.any([controller.signal,AbortSignal.timeout(16000)])
            });
            if (!response.ok) throw new Error();
            const result=await response.json();
            if (current!==mic || !active() || stamp()!==page) { clear(); return; }
            const cmd=commandFrom(result.text,result.confidence);
            // A word in the recorded story can never become a pending action.
            if (speaking && (!cmd || ["choose","custom","confirm","choices"].includes(cmd.kind))) return;
            await handle(cmd);
        } catch {
            if (mic===current) {clear();show("Couldn’t recognize that. Try again.");}
        } finally {
            if (mic===current && active()) setTimeout(()=>{if (mic===current) listen();},300);
        }
    }
    enabled.onchange=()=>enabled.checked ? enable() : off();
    banner.querySelector("button").onclick=()=>off();
    player.source.addEventListener("change",()=>off(),{signal});
    document.addEventListener("numa-reader-page",()=>{clear();if(active())show();},{signal});
    // A user-confirmed Web turn may replace the component. Move the existing
    // stream only within the same reading and never survive a navigation.
    if (transfer) {
        const previous=transfer;
        transfer=undefined;
        clearTimeout(previous.expire);
        previous.cancel();
        if (!document.hidden && readingId(player)===previous.id && player.pages?.dataset.pageKey!==previous.key &&
            player.dataset.busy!=="yes" && player.source.value!=="openRouter") {
            attach(previous.mic);
            const start=()=>{if (active() && !player.speaker && !player.toggle.disabled) void player.read(previous.mic.cinematic);};
            if (player.toggle.disabled) document.addEventListener("numa-reader-page",start,{signal,once:true});
            else start();
        } else release(previous.mic);
    }
    return {
        get active(){return active();},
        off,
        busy(){ if(!handing) off(); },
        remember(word) {
            if (mic) {mic.lastSentence=word;mic.cinematic=player.cinema;}
        },
        disconnect() {
            if (!handing || !activeStream() || !readingId(player)) return off();
            clear();
            const held=mic;mic=undefined;
            held.gate.port.postMessage("hold");
            held.gate.port.onmessage=null;
            const finish=()=>{ if (transfer?.mic===held) {transfer.cancel();transfer=undefined;release(held);} };
            const cancel=()=>{
                document.removeEventListener("visibilitychange",finish);
                window.removeEventListener("pagehide",finish);
            };
            document.addEventListener("visibilitychange",finish);
            window.addEventListener("pagehide",finish);
            transfer={mic:held,id:readingId(player),key:player.pages.dataset.pageKey,expire:setTimeout(finish,4500),cancel};
        }
    };
    function activeStream(){return mic?.stream?.active && !document.hidden;}
}
