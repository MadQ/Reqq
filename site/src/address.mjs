// Where the site will be, from SITE_ADDRESS: https://madq.github.io/Reqq, which has it in a folder. Unset, as on one's own machine, at the root of any host.
const address = process.env.SITE_ADDRESS ? new URL(process.env.SITE_ADDRESS) : null;

export const origin = address?.origin;

/** What every link to a page of the site starts with, before its '/': '/Reqq', or nothing. */
export const base = address?.pathname.replace(/\/$/, '') ?? '';
