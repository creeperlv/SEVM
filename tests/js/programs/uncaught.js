// exit: 1
// An exception that nothing catches ends the program after the output so far.
console.log("before");
setTimeout(() => console.log("never"), 0);
function f() { throw new RangeError("not caught"); }
f();
console.log("never");
