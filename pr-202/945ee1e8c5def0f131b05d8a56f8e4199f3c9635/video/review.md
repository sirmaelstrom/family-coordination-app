### Video review: NEEDS-LOOK (1 finding(s) at major or above)

![60 s clip](clip.gif)

[clip.mp4](clip.mp4) (60.0 s, played at 4.261×, holds 8 moment(s) for 1.5 s)

| at | severity | what a person sees | expected |
|---|---|---|---|
| 1:10.16 | major | On the recipe form, the red 'Something went wrong saving' toast sits on top of the bottom action bar and hides Discard draft, Cancel and Create Recipe, the button the person needs to tap to retry. | The toast should appear clear of the form's action buttons. |
| 0:08.36 | minor | On the Chores page the error toast covers the 'Add a chore' button, which the person needs in order to try again. | The toast should not cover the page's main button. |
| 1:08.88 | minor | When the draft autosaves, the footer gains a status line and a 'Discard draft' button, and the Create Recipe button is squeezed so its label wraps onto two lines. | The footer should fit at 390 px with 'Create Recipe' on one line and the buttons staying put. |
| 2:35.48 | minor | The empty New Recipe form is replaced for about a quarter second by a mostly blank 'Loading...' page with the site footer, then the same empty form returns. The panel does not show whether the run reloaded the page here (likely the start of 13b); if it did not, this is a major flash. | The form should hold still unless the run opens it again. |
| 1:46.72 | minor | The empty New Recipe form goes completely blank, including the bottom navigation, then the same empty form returns. The panel does not show whether the run reloaded the page here; if it did not, this is a major flash. | The form should hold still unless the run opens it again. |
| 1:05.76 | note | A fully blank dark frame appears between the Chores page and the New Recipe form, apparently an ordinary page load when the run moved to the recipe case. | Nothing to fix if this was a direct page load by the run. |
| 0:01.72 | note | After the successful retry, the earlier 'Something went wrong adding the chore' toast is still stacked above 'Added ...', so failure and success show together. The same happens at 0:22.84 (p10) and 0:31.00 (p14). | Ideally the old error toast is cleared when the retry succeeds. |
| 0:22.84 | note | The 'Coming up' count goes from 8 to 10 across the 'Dust the shelves' case, consistent with both the lost-answer save and the renamed chore now existing. | This follows if a renamed retry is meant to create a second chore; worth confirming that is intended. |

Judge: No crash, raw ids or stuck sheet appears in the panels and case 6 behaves as described, but the error toast covers action buttons, the recipe footer is cramped and two brief blank or loading flashes need checking against the run's reloads; the end results of most of cases 7 to 15 are not shown in these panels, so they are not judged.

<sub>204.5 s recording at 25 fps · every frame compared · 112 moment(s) of change, 1 flash(es) · 24 panel(s) shown to the judge · judge claude-sonnet-5-6 read 24/24, $0.161, 47 s. Runner verdict: none.</sub>

> Reviewer: this clip and the findings table are this PR's evidence of how the UI behaved, from a recording of the real run, watched frame by frame. A review sandbox cannot start a browser, so read them instead of trying one, and say in your review which finding (or "none") you relied on.
