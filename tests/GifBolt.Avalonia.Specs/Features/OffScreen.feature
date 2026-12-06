Feature: Avalonia pauses an animation that cannot be seen

  Scenario: An image far down in a scroll viewer is suspended until scrolled to
    Given a GIF image 2000 pixels down in a scroll viewer
    Then the animation is suspended
    When I scroll to the image
    Then the animation resumes
    When I scroll back to the top
    Then the animation is suspended

  Scenario: A user pause is not undone by scrolling
    Given a GIF image 2000 pixels down in a scroll viewer
    When I scroll to the image
    And the animation resumes
    And I pause the animation
    And I scroll back to the top
    And I scroll to the image
    Then the animation stays paused

  Scenario: A user play of an off-screen image waits for it to come into view
    Given a GIF image 2000 pixels down in a scroll viewer
    When I pause the animation
    And I play the animation
    Then the animation is suspended
    When I scroll to the image
    Then the animation resumes

  Scenario: A minimized window suspends the animation
    Given a GIF image 0 pixels down in a scroll viewer
    Then the animation resumes
    When I minimize the window
    Then the animation is suspended
    When I restore the window
    Then the animation resumes
