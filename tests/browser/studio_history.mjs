import test from "node:test";
import assert from "node:assert/strict";
import { matchTurn, elapsedSummary, orderTurns } from "../../src/Numa.BookStudio.UI/wwwroot/playtest-history.js";

const turns = [
    { number: 13, title: "L’épingle dorée", chapter: "3", type: "chosen", suggestions: ["Demander à Léa", "Walk home"],
        viewpoints: ["Léa", "Claude"], positions: ["Le quai — sud", "Station", "Léa", "Claude"], minutes: 3 },
    { number: 12, title: "Écouter Léa", chapter: "13", type: "typed", suggestions: [],
        viewpoints: ["Léa"], positions: ["La gare", "Léa"], minutes: 0 },
    { number: 3, title: "Wait", chapter: "3", type: "typed", suggestions: ["Call the pilot"],
        viewpoints: ["Lou"], positions: ["The platform", "Lou"], minutes: null },
    { number: 2, title: "Choose Léa", chapter: "selection", type: "chosen", suggestions: [],
        viewpoints: ["Léa"], positions: ["Character selection", "Léa"], minutes: 2 }
];
const matching = options => turns.filter(turn => matchTurn(turn, { query: "", ...options }));

test("search saved labels and exact turn numbers, with relaxed accents and punctuation", () => {
    assert.equal(matchTurn(turns[0], { query: " L'EPINGLE  doree " }), "action");
    assert.equal(matchTurn(turns[0], { query: "demander a lea" }), "suggestion");
    assert.deepEqual(matching({ query: "Léa walk" }), []);
    assert.deepEqual(matching({ query: "typed" }), []);
    assert.deepEqual(matching({ query: "3" }), []);
    assert.deepEqual(matching({ query: "Turn 3" }), [turns[2]]);
    assert.equal(matchTurn(turns[0], { query: "quai - sud" }), "position");
});

test("combine exact chapter, action type and alternate suggestion filters", () => {
    assert.deepEqual(matching({ chapter: "3" }), [turns[0], turns[2]]);
    assert.deepEqual(matching({ chapter: "selection" }), [turns[3]]);
    assert.deepEqual(matching({ type: "chosen", withSuggestions: true }), [turns[0]]);
    assert.deepEqual(matching({ chapter: "3", type: "typed", query: "pilot", withSuggestions: true }), [turns[2]]);
    assert.deepEqual(matching({ chapter: "13", withSuggestions: true }), []);
    assert.deepEqual(matching({ viewpoint: "Claude" }), [turns[0]]);
    assert.deepEqual(matching({ viewpoint: "Léa", type: "typed" }), [turns[1]]);
    assert.deepEqual(matching({}), turns);
});

test("review matching turns chronologically without changing the saved order", () => {
    const matchingTurns = matching({ viewpoint: "Léa" });
    assert.deepEqual(orderTurns(matchingTurns, true).map(turn => turn.number), [2, 12, 13]);
    assert.deepEqual(orderTurns(matchingTurns, false).map(turn => turn.number), [13, 12, 2]);
});

test("sum only elapsed time for matching turns and never count unknown time as zero", () => {
    const summary = filters => elapsedSummary(matching(filters), turns.length);
    assert.equal(summary({}), "4 of 4 turns · 5 min recorded · 1 duration unknown");
    assert.equal(summary({ chapter: "13" }), "1 of 4 turns · 0 min elapsed");
    assert.equal(summary({ type: "chosen" }), "2 of 4 turns · 5 min elapsed");
    assert.equal(summary({ query: "pilot" }), "1 of 4 turns · Time unknown");
    assert.equal(summary({ chapter: "0" }), "No matching turns");
});
