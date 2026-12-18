// Capture bounded phrases, never a continuous recording. While the reader
// speaks a confirmation prompt, discard even the short pre-roll.
class SpeechGate extends AudioWorkletProcessor {
    constructor() {
        super();
        this.enabled = false;
        this.port.onmessage = event => {
            this.enabled = event.data === "listen";
            this.reset();
        };
        this.reset();
    }

    reset() {
        this.frames = [];
        this.count = this.spoken = this.silence = 0;
        this.active = false;
        this.noise = .001;
    }

    process(inputs) {
        const input = inputs[0]?.[0];
        if (!this.enabled || !input?.length) return true;
        let energy = 0;
        for (const sample of input) energy += sample*sample;
        const rms = Math.sqrt(energy/input.length);
        const voiced = rms >= Math.max(.005, this.noise * 3);
        this.frames.push(input.slice());
        this.count += input.length;
        if (!this.active) {
            if (!voiced) this.noise += (rms-this.noise) * .025;
            if (this.count > .23*sampleRate) this.count -= this.frames.shift().length;
            this.spoken = voiced ? this.spoken+input.length : Math.max(0,this.spoken-input.length);
            if (this.spoken >= .055*sampleRate) this.active = true;
        } else {
            if (voiced) this.spoken += input.length;
            this.silence = voiced ? 0 : this.silence + input.length;
            if (this.count >= sampleRate*8) {
                this.enabled = false;
                this.port.postMessage("too-long");
                this.reset();
            } else if (this.silence > .62*sampleRate) {
                if (this.spoken > .115*sampleRate) {
                    const phrase = new Float32Array(this.count);
                    let i=0;
                    for (const frame of this.frames) { phrase.set(frame,i); i+=frame.length; }
                    this.enabled = false;
                    this.port.postMessage(phrase,[phrase.buffer]);
                }
                this.reset();
            }
        }
        return true;
    }
}
registerProcessor("numa-command-gate",SpeechGate);
