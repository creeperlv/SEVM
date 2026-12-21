// For Node.js: finds the separate modules by their names, as the module resolver of sevm-urt does.
import { registerHooks } from "node:module";
registerHooks({
    resolve(name, context, next) {
        return next(/^[a-z]+$/.test(name) ? new URL(`./libraries/${name}.js`, import.meta.url).href : name, context);
    }
});
