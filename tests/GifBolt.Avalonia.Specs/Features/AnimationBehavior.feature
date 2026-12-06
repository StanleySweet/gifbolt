Feature: Avalonia animation behavior

  Scenario: The attached properties have their defaults
    Given an image
    Then AutoStart is true
    And the repeat behavior is "Forever"
    And there is no controller

  Scenario: A GIF file is loaded and played
    Given an image
    When I set the source to the sample GIF
    Then a controller appears
    And the controller has more than 1 frame
    And the image shows a bitmap
    And the animation is playing

  Scenario: AutoStart false loads without playing
    Given an image
    And AutoStart is set to false
    When I set the source to the sample GIF
    Then a controller appears
    And the animation is not playing

  Scenario: A stream can be the source
    Given an image
    When I set the source to a stream of the sample GIF
    Then a controller appears
    And the animation is playing

  Scenario: Clearing the source removes the controller
    Given an image
    When I set the source to the sample GIF
    And a controller appears
    And I clear the source
    Then there is no controller

  Scenario: A missing file does not create a playing controller
    Given an image
    When I set the source to a file that does not exist
    Then the animation is not playing
