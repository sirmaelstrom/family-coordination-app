### Video review: NEEDS-LOOK (7 finding(s) at major or above)

![24 s clip](clip.gif)

[clip.mp4](clip.mp4) (23.5 s, holds 7 moment(s) for 1.5 s)

| at | severity | what a person sees | expected |
|---|---|---|---|
| 0:00.08 | major | As the recording opens, a page with the Today tab selected and 'Loading...' shows briefly, then the Meal plan view replaces it with the Meal plan tab selected. | The view being opened should appear directly, with its own tab selected, without passing through another tab's loading screen. |
| 0:11.24 | major | Meal plan first draws with a tall empty 'Tonight's dinner' block, then three recipe cards pop in and the large '+ Add dinner' button jumps upward. | Space for the suggestion cards should be held, or the block drawn once, so the button does not move. |
| 0:10.04 | major | Going from Meal plan to Today, the whole screen, header included, blinks to an empty dark page before the new view appears. | The header should stay in place and only the content should change. |
| 0:10.40 | major | Going from Today to Chores, the whole screen, header included, blinks to an empty dark page. | The header should stay in place and only the content should change. |
| 0:10.80 | major | Going from Chores to Shopping List, the whole screen, header included, blinks to an empty dark page. | The header should stay in place and only the content should change. |
| 0:11.52 | major | Going from Meal plan to Recipes, the whole screen, header included, blinks to an empty dark page. | The header should stay in place and only the content should change. |
| 0:11.88 | major | Going from Recipes to Settings, the whole screen, header included, blinks to an empty dark page. | The header should stay in place and only the content should change. |

Judge: Every view ends up fully drawn with no error page or overlap, but the opening passes through a Today loading screen, Meal plan jumps as its cards arrive, and view changes blink blank (the panels cannot show whether the run clicked in-app links or did full page loads; if full loads, the p02, p03, p04, p06 and p07 blinks may be a recording artifact rather than a defect).

<sub>13.0 s recording at 25 fps · every frame compared · 7 moment(s) of change, 0 flash(es) · 7 panel(s) shown to the judge · judge claude-sonnet-5-6 read 7/7, $0.166, 25 s. Runner verdict: red.</sub>

> Reviewer: this clip and the findings table are this PR's evidence of how the UI behaved, from a recording of the real run, watched frame by frame. A review sandbox cannot start a browser, so read them instead of trying one, and say in your review which finding (or "none") you relied on.
