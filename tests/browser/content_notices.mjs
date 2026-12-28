import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { runInNewContext } from "node:vm";

const script = readFileSync(new URL("../../src/Numa.Web/wwwroot/reading-display.js", import.meta.url), "utf8");

function display(storage) {
    const listeners = new Map();
    const document = {
        documentElement:{dataset:{},removeAttribute(){}},
        querySelector:()=>null,dispatchEvent(){},
        addEventListener(type,fn){ listeners.set(type,fn); }
    };
    const window = new EventTarget();
    runInNewContext(script,{window,document,localStorage:storage,Event,CustomEvent,clearTimeout,setTimeout});
    return {
        pause:window.numaPauseForNotice,
        presentation:window.numaPassageSettings,
        levels:window.numaTreatmentLevels,
        change(name,value){
            listeners.get("change")({target:{
                dataset:{notice:name},value,checked:value,closest:()=>({}),
                matches:selector=>selector==="[data-notice]"
            }});
        }
    };
}

test("Explicit notice settings stay in this browser, independent of reading or display profiles",()=>{
    const data=new Map();
    const storage={getItem:key=>data.get(key),setItem:(key,value)=>data.set(key,value)};
    let view=display(storage);
    assert.equal(view.pause([[3,3,3]]),false);
    view.change("language","2");
    assert.equal(view.pause([[3,1,3]]),false);
    assert.equal(view.pause([[0,2,0],[0,0,0]]),true);
    view.change("intensity","3");
    view.change("detail","1");
    view=display(storage);
    assert.equal(view.pause([[2,1,0]]),false);
    assert.equal(view.pause([[2,1,0],[3,0,0]]),true);
    assert.equal(view.pause([[0,0,1]]),true);
    view.change("all",true);
    assert.equal(display(storage).pause([[0,0,0]]),true);
    assert.deepEqual([...data.keys()],["numa.content-notices.v1"]);
    assert.deepEqual(JSON.parse([...data.values()][0]),{all:true,intensity:3,language:2,detail:1,violence:4,sexual:4,
        brief:false,hideArt:false,muteVoice:false,muteEffects:false});
});

test("Local narrative levels persist only bounded, chosen intensities",()=>{
    const data=new Map();
    const storage={getItem:key=>data.get(key),setItem:(key,value)=>data.set(key,value)};
    const settings=display(storage).levels;
    assert.deepEqual({...settings.read()},{});
    settings.save({all:1,sensory:3,emotion:0,pace:-1,book:"private",paragraph:"never",material:99});
    assert.deepEqual({...display(storage).levels.read()},{all:1,sensory:3,emotion:0});
    assert.deepEqual([...data.keys()],["numa.narrative-levels.v1"]);
});

test("Older settings migrate and separate themes, text, illustration, voice and effects",()=>{
    let data=JSON.stringify({intensity:3});
    const storage={getItem:()=>data,setItem:(_,value)=>data=value};
    let view=display(storage);
    assert.equal(view.pause([[3,0,0]]),true);
    assert.equal(view.pause([[0,0,0,3,3]]),false);
    view.change("sexual","2");
    view.change("violence","3");
    view.change("brief",true);
    view.change("hideArt",true);
    view.change("muteVoice",true);
    view=display(storage);
    assert.deepEqual({...view.presentation([[0,0,0,2,1]])},
        {pause:false,brief:true,hideArt:true,muteVoice:true,muteEffects:false});
    assert.equal(view.presentation([[0,0,0,0,2]]).pause,true);
    assert.equal(view.presentation([[0,0,0,3,0]]).pause,true);
    view.change("muteEffects",true);
    view.change("muteVoice",false);
    assert.deepEqual({...view.presentation([])},
        {pause:false,brief:false,hideArt:true,muteVoice:false,muteEffects:true});
});
