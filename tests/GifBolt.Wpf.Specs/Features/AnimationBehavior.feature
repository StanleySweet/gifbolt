Feature: XamlAnimatedGif compatible attached properties

  Scenario: The attached properties have the XamlAnimatedGif defaults
    Given an image in a window
    Then AutoStart is true
    And CacheFramesInMemory is false
    And AnimateInDesignMode is false
    And the repeat behavior is the default
    And there is no animator

  Scenario: A GIF file is loaded, announced and played
    Given an image in a window
    When I set the source to the sample GIF
    Then the Loaded event is raised
    And the animator has more than 1 frame
    And the animation is playing
    And the current frame changes

  Scenario: AutoStart false loads without playing
    Given an image in a window
    And AutoStart is set to false
    When I set the source to the sample GIF
    Then the Loaded event is raised
    And the animation is paused
    When I play the animator
    Then the animation is playing
    And the AnimationStarted event is raised

  Scenario: Pause stops the frames and Rewind returns to the first frame
    Given an image in a window
    When I set the source to the sample GIF
    And the current frame changes
    And I pause the animator
    Then the animation is paused
    When I rewind the animator
    Then the current frame index is 0

  Scenario: A repeat count ends the animation
    Given an image in a window
    And the repeat behavior is set to "1x"
    When I set the source to the sample GIF
    Then the AnimationCompleted event is raised
    And the animation is complete

  Scenario: A repeat duration ends the animation
    Given an image in a window
    And the repeat behavior is set to "0:0:0.5"
    When I set the source to the sample GIF
    Then the AnimationCompleted event is raised

  Scenario: A missing file raises the Error event
    Given an image in a window
    When I set the source to a file that does not exist
    Then the Error event is raised for loading

  Scenario: A stream can be the source
    Given an image in a window
    When I set the source stream to the sample GIF
    Then the Loaded event is raised
    And the animator has more than 1 frame

  Scenario: A source that is not a GIF is shown as a static image
    Given an image in a window
    When I set the source stream to a PNG
    Then the Loaded event is raised
    And the image shows a static picture
    And there is no animator

  Scenario: Clearing the source removes the animator
    Given an image in a window
    When I set the source to the sample GIF
    And the Loaded event is raised
    And I clear the source
    Then there is no animator

  Scenario: Setting the current frame shows that frame
    Given an image in a window
    And AutoStart is set to false
    When I set the source to the sample GIF
    And the Loaded event is raised
    And I set the animator frame to 1
    Then the current frame index is 1

  Scenario: An image scrolled out of its scroll viewer pauses and resumes when scrolled back
    Given an image far down in a scroll viewer
    When I set the source to the sample GIF
    Then the animation is paused
    When I scroll the viewer to the image
    Then the animation is playing
    When I scroll the viewer to the top
    Then the animation is paused
