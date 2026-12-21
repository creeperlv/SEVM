// A part of C's stdio.h, for hosts that have the four syscalls below.
import { syscall, createBuffer } from "sevm:host";

const NAMESPACE = 0x0100, FREAD = 3, FWRITE = 4, FOPEN = 5, FCLOSE = 6;

export const EOF = -1;

/** Opens a file with mode r, w, a, r+, w+ or a+. Returns null after an error. A stream is a number of the host. */
export const fopen = (path, mode) => syscall(NAMESPACE, FOPEN, path, mode) || null;

/** Waits until the buffer is full. Returns the number of bytes, fewer at the end of the file or after an error. */
export const fread = (buffer, stream) => syscall(NAMESPACE, FREAD, buffer, 1, buffer.length, stream);

/** Writes the first bytes of a buffer. Returns the number of written bytes, fewer than length after an error. */
export const fwrite = (buffer, length, stream) => syscall(NAMESPACE, FWRITE, buffer, 1, length, stream);

/** Returns 0, or EOF after an error. Do not use the stream after this. */
export const fclose = stream => syscall(NAMESPACE, FCLOSE, stream);

export const stdin = fopen("/dev/stdin", "r"), stdout = fopen("/dev/stdout", "w"), stderr = fopen("/dev/stderr", "w");

/** Writes text. Returns EOF after an error. */
export function fputs(text, stream) {
    const buffer = createBuffer(text.length * 3); // enough for UTF-8
    const length = buffer.write(text);
    return fwrite(buffer, length, stream) === length ? 0 : EOF;
}

/** Writes a line to stdout. Returns EOF after an error. */
export const puts = text => fputs(text + "\n", stdout);
