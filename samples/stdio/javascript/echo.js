// Copies standard input to standard output, line by line.
//; in: first line
//; in:   second, with ; and ünïcödé
//; in: last
//; out: first line
//; out:   second, with ; and ünïcödé
//; out: last
//; expect: exit 0
import { createBuffer } from "sevm:host";
import { fread, fwrite, stdin, stdout } from "./stdio.js";

const one = createBuffer(1), line = createBuffer(256);
let length = 0, more;
do {
    more = fread(one, stdin) === 1;
    if (more)
        line.set(length++, one.get(0));
    // Not only when the buffer is full, so that each line comes back at once.
    if (!more || one.get(0) === 10 || length === line.length) {
        if (fwrite(line, length, stdout) !== length)
            throw new Error("cannot write");
        length = 0;
    }
} while (more);
