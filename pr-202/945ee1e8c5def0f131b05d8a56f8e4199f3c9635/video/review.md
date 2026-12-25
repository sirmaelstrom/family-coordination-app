### Video review: NEEDS-LOOK (2 finding(s) at major or above)

![22 s clip](clip.gif)

[clip.mp4](clip.mp4) (22.1 s, holds 6 moment(s) for 1.5 s)

| at | severity | what a person sees | expected |
|---|---|---|---|
| 0:00.12 | major | The meal plan first draws with a tall Today tile and "Add dinner" in its middle. Moments later the button jumps up by roughly 180 px and three recipe tiles (Chicken Stir Fry, Grilled Salmon, Spaghetti Bolognese) appear beneath it. | The Today tile should hold space for the suggestions, or draw once with them, so the button does not move. |
| 0:11.20 | major | Returning to the meal plan repeats the same jump: the large "Add dinner" starts mid-tile, then leaps upward as the three recipe tiles pop in. | The view should open in its final layout with no shift. |
| 0:10.40 | minor | Going from Today to Chores, the whole screen goes blank, including the top navigation bar, before Chores appears. I could not tell from the panel whether this is an intended fade or a full page load by the run. | The navigation bar should stay on screen while the content changes. |
| 0:10.76 | minor | Going from Chores to Shopping List, the whole screen, navigation bar included, blinks blank. The cause (fade or full page load) is not settled. | The navigation bar should stay on screen while the content changes. |
| 0:11.56 | minor | Going from the meal plan to Recipes, the whole screen, navigation bar included, blinks blank. The cause (fade or full page load) is not settled. | The navigation bar should stay on screen while the content changes. |
| 0:11.96 | minor | Opening Settings shows a "Loading..." line for a split second before the Manage Categories content replaces it. | Content that loads this quickly should appear without a momentary loading message. |

Judge: Every view settles into a complete page with no error or crash, but the meal plan's "Add dinner" button visibly jumps both times the view opens, and several view changes blink blank or show a brief loading line.

<sub>13.1 s recording at 25 fps · every frame compared · 7 moment(s) of change, 0 flash(es) · 7 panel(s) shown to the judge · judge claude-sonnet-5-6 read 7/7, $0.166, 26 s. Runner verdict: red.</sub>

> Reviewer: this clip and the findings table are this PR's evidence of how the UI behaved, from a recording of the real run, watched frame by frame. A review sandbox cannot start a browser, so read them instead of trying one, and say in your review which finding (or "none") you relied on.
