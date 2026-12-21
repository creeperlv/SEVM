// A small task scheduler: classes, generators, Map, destructuring, async functions and timers.
//; out: task       wave  ms
//; out: fetch      1     3
//; out: configure  1     1
//; out: compile    2     5
//; out: test       3     4
//; out: mean 3.25, longest 5
//; out: Error: nobody can start: a, b
import { table } from "./text.js";
import { Statistics } from "statistics";

class Task {
    #done = false;
    constructor(name, { cost = 1, needs = [] } = {}) {
        Object.assign(this, { name, cost, needs });
    }
    get isDone() { return this.#done; }
    async run() {
        await new Promise(resolve => setTimeout(resolve, this.cost));
        this.#done = true;
        return this.cost;
    }
}

// Tasks whose needs are done, wave by wave
function* waves(tasks) {
    const byName = new Map(tasks.map(t => [t.name, t]));
    let open = tasks;
    while (open.length > 0) {
        const ready = open.filter(t => t.needs.every(n => byName.get(n)?.isDone));
        if (ready.length === 0)
            throw new Error(`nobody can start: ${open.map(t => t.name).join(", ")}`);
        yield ready;
        open = open.filter(t => !t.isDone);
    }
}

async function runAll(tasks) {
    const statistics = new Statistics(), rows = [];
    let wave = 0;
    for (const ready of waves(tasks)) {
        wave++;
        const costs = await Promise.all(ready.map(t => t.run()));
        costs.forEach((cost, i) => {
            statistics.add(cost);
            rows.push([ready[i].name, wave, cost]);
        });
    }
    console.log(table(["task", "wave", "ms"], rows));
    console.log(`mean ${statistics.mean.toFixed(2)}, longest ${statistics.max}`);
}

runAll([
    new Task("compile", { cost: 5, needs: ["fetch", "configure"] }),
    new Task("fetch", { cost: 3 }),
    new Task("configure"),
    new Task("test", { cost: 4, needs: ["compile"] })
])
    .then(() => runAll([new Task("a", { needs: ["b"] }), new Task("b", { needs: ["a"] })]))
    .catch(e => console.log(String(e)));
