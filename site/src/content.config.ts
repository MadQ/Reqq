import { defineCollection } from 'astro:content';
import { docsLoader } from '@astrojs/starlight/loaders';
import { docsSchema } from '@astrojs/starlight/schema';
import { z } from 'astro/zod';

export const collections = {
	docs: defineCollection({
		loader: docsLoader(),
		// words: other languages' names for what a page is about, which the search finds it by. minor: comes after other pages in a search.
		schema: docsSchema({ extend: z.object({ words: z.array(z.string()).optional(), minor: z.boolean().optional() }) }),
	}),
};
