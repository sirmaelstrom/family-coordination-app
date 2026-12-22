# A retried add no longer puts the item on the list twice

**0:00** When the connection drops just after an item saves, tapping Add again should not add it twice.

**0:06** (The first add was saved, but the app says it failed) Before: the server saves Milk, but the answer never arrives, so the app says it couldn't add it. I tap Add again, reopen the list, and Milk is there twice.

**0:18** (The saved Milk appears behind the box, and the retry finds it) Now, the saved Milk already shows behind the box. Tapping Add again is recognized as the same add, so there is still only one after reopening the list.

**0:29** (Someone else removes Milk before the second tap) Before: the same dropped answer, but someone else removes Milk before I tap Add again. The retry puts it back on the list.

**0:38** (Milk stays removed, and the app explains) Now, Milk stays off the list. The app says it was already added, has since been removed, and was not added again.
