import { setupServer } from "msw/node";
import { handlers } from "./handlers";

/** MSW server shared by the whole suite; started and stopped in `setup.ts`. */
export const server = setupServer(...handlers);
