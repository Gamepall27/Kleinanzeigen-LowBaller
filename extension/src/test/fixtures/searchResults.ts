/**
 * Synthetic HTML that mirrors the structure of kleinanzeigen.de search results (verified December 2026).
 * Texts are invented test data; class names are shortened where irrelevant.
 */
export const resultCard = (id: string, title: string, price: string, options: { oldPrice?: string; badge?: string; pro?: boolean; date?: string } = {}) => `
<li data-clickable="card" class="relative mb-xsmall">
  <article class="flex justify-between p-medium" data-adid="${id}" data-href="/s-anzeige/${title.toLowerCase().replace(/[^a-z0-9]+/g, '-')}/${id}-173-1234">
    <div class="relative z-raised basis-[200px]">
      <a class="inline-flex" href="/s-anzeige/x/${id}-173-1234"><div data-image-container=""><div class="absolute">3</div></div></a>
    </div>
    <div class="z-raised flex grow basis-[398px] flex-col overflow-hidden pl-medium">
      <div class="mb-xsmall flex items-start justify-between text-bodyRegular">
        <div class="flex items-center gap-xxsmall text-onSurfaceNonessential"><span>10115 Mitte</span></div>
        <div class="flex items-center gap-xxsmall text-onSurfaceNonessential"><span>${options.date ?? 'Heute, 13:47'}</span></div>
      </div>
      <div class="flex flex-col">
        <h3 class="mb-xsmall line-clamp-2 text-title3 font-strong"><a class="inline-flex" href="/s-anzeige/x/${id}-173-1234">${title}</a></h3>
        <p class="mb-xsmall text-bodyRegular text-onSurfaceSubdued">Beschreibung für ${title}. Sehr guter Zustand...</p>
        <div class="flex"><p class="my-xsmall text-title3 font-strong text-secondary">${price}</p>${options.oldPrice ? `<p class="m-xsmall text-title3 text-onSurfaceNonessential line-through">${options.oldPrice}</p>` : ''}</div>
      </div>
      <div><p class="flex">${options.badge ? `<span class="mr-xsmall inline-flex">${options.badge}</span>` : ''}<span data-dhl-promotion="" class="mr-xsmall inline-flex">Versand möglich</span></p>
      ${options.pro ? '<div class="my-xsmall truncate"><a href="/pro/shop" title="Zum shop"><div class="mr-xsmall inline-block">PRO</div></a><a href="/pro/shop"><span>Shop</span></a></div>' : ''}</div>
    </div>
  </article>
</li>`;

export const searchPage = (cards: string[]) => `<main><ul id="srchrslt-adtable">${cards.join('')}</ul></main>`;
