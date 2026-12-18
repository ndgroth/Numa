import test from "node:test";
import assert from "node:assert/strict";
import { actorPositions } from "../../src/Numa.Application/SoundAssets/reading-dialogue.js";
import { speechRequests } from "../../src/Numa.Application/SoundAssets/reading-voices.js";

const narrator = text=>({voice:{locale:"en"},text});
const actor = (name="Ada",key="aa")=>({name,voice:{key,locale:"en"},text:"Come in."});

test("only preceding visible evidence places a speaker",()=>{
    for (const context of ["Ada looked at her left hand.", "Ada looked over the phone.",
        "If Ada spoke from the left it would be clearer.", "She remembered Ada spoke from his left.",
        "“Ada spoke from the left.”", "Jo's voice came from the left.", "Ada said nothing.",
        "Ada stood to the left but Jo sat to the right."]) {
        const place=actorPositions();
        place(narrator(context));
        assert.equal(place(actor()),undefined,context);
    }
    const place=actorPositions();
    place(narrator("Ada spoke from the left through the closed door."));
    const direction=place(actor());
    assert.ok(direction.pan<0 && direction.obstacle==="door");
    assert.equal(place(actor("Jo","bb")),undefined);
    assert.deepEqual(place(actor()),direction);
    place(narrator("They entered the kitchen."));
    assert.equal(place(actor()),undefined);
});

test("phone and speaker channels stay outside both paid and prepared speech inputs",()=>{
    const place=actorPositions();
    place(narrator("Ada’s voice came over the telephone."));
    const line=actor();
    assert.equal(place(line).channel,"phone");
    assert.deepEqual([...speechRequests(line)],[{...line.voice,text:line.text}]);
    place(narrator("He hung up."));
    assert.equal(place(line),undefined);
    assert.equal(place(actor("House","cc")).channel,"speaker");
    place(narrator("Ada asked from across the room."));
    assert.equal(place(line).distance,"far");
});
