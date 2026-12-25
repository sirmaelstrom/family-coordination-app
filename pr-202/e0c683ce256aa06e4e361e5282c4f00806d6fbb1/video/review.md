### Video review: NEEDS-LOOK (4 finding(s) at major or above)

![60 s clip](clip.gif)

[clip.mp4](clip.mp4) (60.0 s, played at 4.256×, holds 8 moment(s) for 1.5 s)

| at | severity | what a person sees | expected |
|---|---|---|---|
| 1:46.76 | major | The whole screen, header and bottom bar included, goes blank and dark between two identical empty new-recipe forms (/home/sirm/.t3/scratch/addonce-pr-work/drive/r4-new/video-review/panels/p23.png). It may be the script reloading the page; the panel cannot settle that. | The form stays on screen, or a reload shows the app shell or a loading state rather than an empty screen. |
| 2:35.44 | major | The same full blank screen appears again between two identical empty new-recipe forms (/home/sirm/.t3/scratch/addonce-pr-work/drive/r4-new/video-review/panels/p24.png). It may also be a scripted page load. | No empty app screen once the connection is back. |
| 1:09.04 | major | While the name is being typed, the draft autosave changes the bottom action bar: a status line appears, 'Discard draft' is inserted, Cancel moves, and 'Create Recipe' shrinks and wraps onto two lines (/home/sirm/.t3/scratch/addonce-pr-work/drive/r4-new/video-review/panels/p21.png). | The action buttons keep their place and size, with room reserved for the draft status and Discard, and 'Create Recipe' stays on one line. |
| 1:10.32 | major | The 'Something went wrong saving' toast sits on top of the Discard draft, Cancel and Create Recipe buttons, the ones needed to try again (/home/sirm/.t3/scratch/addonce-pr-work/drive/r4-new/video-review/panels/p22.png). | The toast appears above the action bar and leaves the buttons visible and tappable. |
| 0:08.28 | minor | On the chores list, toasts cover the '+ Add a chore' button. This also shows in the 'already done' toast in p19 and the 'Added' toast before p11 (/home/sirm/.t3/scratch/addonce-pr-work/drive/r4-new/video-review/panels/p04.png). | Toasts sit clear of the primary button. |
| 0:07.96 | minor | When the add sheet closes, the error toast leaves the top of the screen and fades in again at the bottom, so it seems to blink and jump. The same happens in p07 and p19 (/home/sirm/.t3/scratch/addonce-pr-work/drive/r4-new/video-review/panels/p04.png). | The toast stays put, or moves without fading out and back in. |
| 0:01.64 | minor | After a successful retry, the old failure toast is still shown stacked with the 'Added' toast, so the screen says both that it failed and that it was added. This also shows in p10 and p14 (/home/sirm/.t3/scratch/addonce-pr-work/drive/r4-new/video-review/panels/p02.png). | The success clears the earlier failure toast for the same add. |
| 1:05.96 | minor | Going from Chores to the new recipe form, a mostly empty 'Loading…' page with the site footer and a blank Meal plan icon flashes briefly (/home/sirm/.t3/scratch/addonce-pr-work/drive/r4-new/video-review/panels/p20.png). | The form opens without a flash of footer and placeholder. |

Judge: The chore add-and-retry steps in the panels behave as expected apart from toast placement, while the recipe screens show two full blank frames and a shifting action bar; the 24 panels end at 2:35 with lower-priority changes omitted, so most of steps 8–15, including the import dialog and meal plan cases, could not be judged.

<sub>204.3 s recording at 25 fps · every frame compared · 110 moment(s) of change, 0 flash(es) · 24 panel(s) shown to the judge · judge claude-sonnet-5-6 read 24/24, $0.164, 45 s. Runner verdict: none.</sub>

> Reviewer: this clip and the findings table are this PR's evidence of how the UI behaved, from a recording of the real run, watched frame by frame. A review sandbox cannot start a browser, so read them instead of trying one, and say in your review which finding (or "none") you relied on.
