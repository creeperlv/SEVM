// exit: 1
// So does a rejected promise without a handler, after the jobs.
const late = Promise.reject("handled in time");
Promise.resolve().then(() => late.catch(e => console.log(e)));
Promise.resolve().then(() => console.log("job"));
setTimeout(() => console.log("never"), 5);
(async () => { throw new TypeError("nobody waits"); })();
console.log("end");
