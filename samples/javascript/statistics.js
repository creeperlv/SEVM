// A separate module: statistics.sevm. Programs import it by its name.
export class Statistics {
    count = 0;
    sum = 0;
    max = -Infinity;
    add(x) {
        this.count++;
        this.sum += x;
        this.max = Math.max(this.max, x);
    }
    get mean() { return this.sum / this.count; }
}
