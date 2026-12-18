// Local command only. Reuse the browser's chunk and pronunciation policy.
// One input block in, one request array out. Nothing is written to disk here.
import { createInterface } from "node:readline";
import { speechRequests } from "../src/Numa.Application/SoundAssets/reading-voices.js";

for await (const input of createInterface({input: process.stdin, crlfDelay: Infinity})) {
    const {text, voice, narrator, voicedLength, pronunciation} = JSON.parse(input);
    const requests = [];
    function append(words, profile) {
        if (words.trim()) requests.push(...speechRequests({
            text: words.trim(), voice: {...JSON.parse(profile), pronunciation}
        }));
    }
    append(text.slice(0, voicedLength), voice);
    append(text.slice(voicedLength), narrator);
    process.stdout.write(JSON.stringify(requests) + "\n");
}
